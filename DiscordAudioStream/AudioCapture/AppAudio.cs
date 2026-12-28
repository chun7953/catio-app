using System.Text;

using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Plays the audio of the game and the usual mascot on the output of the stream. It is captured from the programs instead
/// of a device, so the output of this program is never captured again. Windows mixes all the sounds.
/// </summary>
internal sealed class AppAudio : IDisposable
{
    private const string CAT = "Cat";
    private const int RETRY_MS = 60_000;

    private readonly uint gameProcessId;
    private readonly Action<bool> onError;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, System.Diagnostics.Stopwatch> failed = new();
    private readonly object updateLock = new();
    private volatile Dictionary<uint, Source> sources = new();
    private string? outputId;
    private volatile bool disposed;
    private Task closing = Task.CompletedTask;

    /// <summary>If a process can't be captured, onError is called from another thread with whether it is the cat.</summary>
    public AppAudio(uint gameProcessId, Action<bool> onError)
    {
        this.gameProcessId = gameProcessId;
        this.onError = onError;
    }

    /// <summary>
    /// Must be called regularly from a background thread, the usual mascot may be started or restarted at any time.
    /// </summary>
    public void Update()
    {
        // Skip it if the previous update has not finished
        if (!Monitor.TryEnter(updateLock))
        {
            return;
        }
        try
        {
            if (!disposed)
            {
                Update(FindWantedProcesses());
            }
        }
        catch (Exception e)
        {
            Logger.Log("Failed to update the captured programs, trying again later:");
            Logger.Log(e);
        }
        finally
        {
            Monitor.Exit(updateLock);
        }
    }

    private Dictionary<uint, string> FindWantedProcesses()
    {
        Dictionary<uint, string> wanted = new();
        SilentMonitor.Update();
        string? newOutput = AudioOutput.FindDevice();
        if (newOutput != outputId)
        {
            // The sources only play on the device that was selected when they were created
            StopSources();
            outputId = newOutput;
        }
        AudioOutput.CheckProblem();
        // Without a silent device, the user would hear everything twice.
        if (newOutput == null)
        {
            return wanted;
        }
        if (Properties.Settings.Default.StreamGameAudio)
        {
            wanted[gameProcessId] = "Game";
        }
        if (Properties.Settings.Default.StreamCatAudio)
        {
            foreach (uint id in CatAudioRouter.FindAudioProcesses())
            {
                wanted[id] = CAT;
            }
        }
        return wanted;
    }

    private void Update(Dictionary<uint, string> wanted)
    {
        // The other threads read the dictionary without waiting, so replace it instead of changing it
        Dictionary<uint, Source> updated = new();
        List<Source> removed = new();
        foreach (KeyValuePair<uint, Source> source in sources)
        {
            if (wanted.ContainsKey(source.Key) && source.Value.IsWorking)
            {
                updated[source.Key] = source.Value;
            }
            else
            {
                removed.Add(source.Value);
            }
        }
        foreach (KeyValuePair<uint, string> process in wanted)
        {
            if (disposed)
            {
                // Dispose is waiting to close the ones that have already been started
                break;
            }
            bool mustWait = failed.TryGetValue(process.Key, out System.Diagnostics.Stopwatch sinceFailure) && sinceFailure.ElapsedMilliseconds < RETRY_MS;
            if (!updated.ContainsKey(process.Key) && !mustWait && TryStart(process.Key, process.Value) is Source source)
            {
                updated[process.Key] = source;
            }
        }
        sources = updated;
        removed.ForEach(s => s.Dispose());
    }

    /// <summary>One line for each captured program, with the volume since the last report.</summary>
    public string Describe()
    {
        StringBuilder text = new();
        foreach (KeyValuePair<uint, Source> source in sources)
        {
            _ = text.AppendLine($"  - {(source.Value.Name == CAT ? Words.CapitalCat : Language.Pick("Game", "ゲーム"))} ({source.Key}): {Language.Pick("peak volume", "最大音量")} {source.Value.TakeReportPeak():P0}");
        }
        foreach (uint id in failed.Keys)
        {
            _ = text.AppendLine($"  - {id}: " + Language.Pick("could not be captured", "取り込めませんでした"));
        }
        return text.Length == 0 ? Language.Pick("  - none", "  - なし") + Environment.NewLine : text.ToString();
    }

    /// <summary>Loudest sample since the last call, from 0 to 1.</summary>
    public float TakePeak(bool cat)
    {
        // The cat may have several processes
        return Math.Min(sources.Values.Where(s => s.Name == CAT == cat).Sum(s => s.TakePeak()), 1);
    }

    /// <summary>
    /// Nothing else is played from now on, but closing everything may take several seconds if Windows doesn't answer, so it
    /// is done in the background.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        foreach (Source source in sources.Values)
        {
            source.Silence();
        }
        closing = Task.Run(() =>
        {
            lock (updateLock)
            {
                StopSources();
            }
        });
    }

    /// <summary>Only needed before closing the program. Must be called after Dispose.</summary>
    public void WaitUntilClosed(int timeoutMs)
    {
        try
        {
            if (!closing.Wait(timeoutMs))
            {
                Logger.Log("Windows is not answering, closing without waiting for the audio");
            }
        }
        catch (AggregateException e)
        {
            Logger.Log(e);
        }
    }

    private void StopSources()
    {
        Dictionary<uint, Source> stopped = sources;
        sources = new();
        foreach (Source source in stopped.Values)
        {
            source.Dispose();
        }
    }

    /// <summary>All the devices of a virtual cable are connected to each other, even if they have different names.</summary>
    public static bool IsVirtualCable(string deviceName)
    {
        // VB-CABLE, and the additional ones: "CABLE-A Input (VB-Audio Cable A)", "Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)"
        return deviceName.IndexOf("(VB-Audio ", StringComparison.OrdinalIgnoreCase) >= 0
            && deviceName.IndexOf("Cable", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private Source? TryStart(uint processId, string name)
    {
        Source? source = null;
        try
        {
            source = new(processId, name, outputId, isStopped: () => disposed);
            source.Start();
            _ = failed.TryRemove(processId, out _);
            Logger.Log($"Capturing the audio of process {processId} ({name})");
            return source;
        }
        catch (Exception e)
        {
            Logger.Log($"Failed to capture the audio of process {processId} ({name}):");
            Logger.Log(e);
            source?.Dispose();
            bool alreadyReported = failed.ContainsKey(processId);
            failed[processId] = System.Diagnostics.Stopwatch.StartNew();
            if (!alreadyReported && !disposed)
            {
                onError(name == CAT);
            }
            return null;
        }
    }

    private sealed class Source : IDisposable
    {
        // If the clocks of the devices are different, the delay would grow slowly
        private static readonly TimeSpan maxDelay = TimeSpan.FromMilliseconds(250);

        private readonly ProcessAudioCapture capture;
        private readonly BufferedWaveProvider buffer;
        private readonly IWavePlayer output;
        private readonly Func<bool> isStopped;
        private readonly object levelsLock = new();
        private int recentPeak;
        private int reportPeak;

        public Source(uint processId, string name, string? outputId, Func<bool> isStopped)
        {
            Name = name;
            this.isStopped = isStopped;
            capture = new(processId);
            buffer = new(capture.WaveFormat) { DiscardOnBufferOverflow = true, BufferDuration = TimeSpan.FromSeconds(1) };
            capture.DataAvailable += OnData;
            output = AudioOutput.Create(outputId);
            output.Init(buffer);
        }

        public string Name { get; }

        public bool IsWorking => capture.IsWorking;

        public float TakeReportPeak()
        {
            lock (levelsLock)
            {
                float result = reportPeak / 32768f;
                reportPeak = 0;
                return result;
            }
        }

        public void Start()
        {
            capture.Start();
            output.Play();
        }

        public float TakePeak()
        {
            lock (levelsLock)
            {
                float result = recentPeak / 32768f;
                recentPeak = 0;
                return result;
            }
        }

        /// <summary>Discards what is still waiting to be played.</summary>
        public void Silence()
        {
            buffer.ClearBuffer();
        }

        public void Dispose()
        {
            capture.Dispose();
            output.Dispose();
        }

        private void OnData(byte[] data, int count)
        {
            if (isStopped())
            {
                return;
            }
            if (buffer.BufferedDuration > maxDelay)
            {
                buffer.ClearBuffer();
            }
            buffer.AddSamples(data, 0, count);
            if (isStopped())
            {
                // It was stopped in the meantime
                buffer.ClearBuffer();
            }

            int peak = 0;
            for (int i = 0; i + 1 < count; i += 2)
            {
                peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(data, i)));
            }
            lock (levelsLock)
            {
                recentPeak = Math.Max(recentPeak, peak);
                reportPeak = Math.Max(reportPeak, peak);
            }
        }
    }
}
