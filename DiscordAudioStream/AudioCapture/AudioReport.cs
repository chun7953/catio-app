using System.Diagnostics;
using System.Text;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DiscordAudioStream.AudioCapture;

/// <summary>Describes which programs are playing audio on each device, to find out why the user hears something.</summary>
internal static class AudioReport
{
    /// <summary>Listens to all the programs during this time. Must not be called from the UI thread.</summary>
    public static string Create(int listenMs)
    {
        StringBuilder report = new();
        HashSet<uint> cat = ProcessTree.AddDescendants(CatProcesses.FindRoots());
        using MMDeviceEnumerator enumerator = new();
        string defaultId = "";
        if (enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        {
            using MMDevice defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            defaultId = defaultDevice.ID;
        }
        List<MMDevice> devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        List<Session> sessions = devices.SelectMany(GetSessions).ToList();

        using OwnAudio own = new();
        Stopwatch time = Stopwatch.StartNew();
        do
        {
            sessions.ForEach(s => s.Measure());
            Thread.Sleep(20);
        }
        while (time.ElapsedMilliseconds < listenMs);

        _ = report.AppendLine(Language.Pick("■ Audio that Discord receives (captured from Catio): ", "■ Discordに渡る音（Catioから取り込んで確認）: ") + own.Describe());
        foreach (MMDevice device in devices)
        {
            _ = report.Append("■ ").Append(device.FriendlyName).Append(IsMuted(device) ? Language.Pick(" (device muted)", "（機器をミュート中）") : "")
                .AppendLine(device.ID == defaultId ? Language.Pick(" (default)", "（既定）") : "");
            foreach (Session session in sessions.Where(s => s.DeviceId == device.ID))
            {
                _ = report.Append("  - ").AppendLine(session.Describe(cat));
            }
        }
        devices.ForEach(d => d.Dispose());
        return report.ToString();
    }

    private static bool IsMuted(MMDevice device)
    {
        try
        {
            return device.AudioEndpointVolume.Mute;
        }
        catch (Exception e)
        {
            Logger.Log("Unable to read the volume of a device: " + e.Message);
            return false;
        }
    }

    /// <summary>Captures what this program is playing, in the same way as the programs that stream its window.</summary>
    private sealed class OwnAudio : IDisposable
    {
        private readonly ProcessAudioCapture? capture;
        private readonly string? error;
        private int peak;

        public OwnAudio()
        {
            using Process process = Process.GetCurrentProcess();
            ProcessAudioCapture created = new((uint)process.Id);
            created.DataAvailable += (data, count) =>
            {
                for (int i = 0; i + 1 < count; i += 2)
                {
                    peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(data, i)));
                }
            };
            try
            {
                created.Start();
                capture = created;
            }
            catch (Exception e)
            {
                error = e.Message;
                created.Dispose();
            }
        }

        public string Describe()
        {
            return error == null ? Language.Pick("peak volume", "最大音量") + $" {peak / 32768f:P0}" : Language.Pick("could not be checked: ", "調べられませんでした: ") + error;
        }

        public void Dispose()
        {
            capture?.Dispose();
        }
    }

    private static List<Session> GetSessions(MMDevice device)
    {
        List<Session> result = new();
        try
        {
            SessionCollection sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionControl control = sessions[i];
                if (!control.IsSystemSoundsSession && control.State != AudioSessionState.AudioSessionStateExpired)
                {
                    result.Add(new(device.ID, control));
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("Failed to list the audio sessions of a device:");
            Logger.Log(e);
        }
        return result;
    }

    private sealed class Session
    {
        private readonly AudioSessionControl control;
        private float peak;
        private bool active;

        public Session(string deviceId, AudioSessionControl control)
        {
            DeviceId = deviceId;
            this.control = control;
        }

        public string DeviceId { get; }

        public void Measure()
        {
            peak = Math.Max(peak, control.AudioMeterInformation.MasterPeakValue);
            active |= control.State == AudioSessionState.AudioSessionStateActive;
        }

        public string Describe(HashSet<uint> cat)
        {
            uint id = control.GetProcessID;
            string mark = cat.Contains(id) ? Language.Pick($" [{Words.Cat}]", $"［{Words.Cat}］") : "";
            string mute = control.SimpleAudioVolume.Mute ? Language.Pick(" (muted)", "（ミュート）") : "";
            return $"{GetProcessName(id)}{mark}: {(active ? Language.Pick("playing", "再生中") : Language.Pick("idle", "待機中"))}{mute}, {Language.Pick("volume", "音量")} {peak:P0}";
        }
    }

    private static string GetShortName(uint id)
    {
        try
        {
            using Process process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return "?";
        }
    }

    private static string GetProcessName(uint id)
    {
        try
        {
            using Process process = Process.GetProcessById((int)id);
            if (!process.ProcessName.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase))
            {
                return process.ProcessName;
            }
            // Many programs use WebView2, so tell which one has started it
            return $"WebView2 ({id}) ← {string.Join(" ← ", ProcessTree.GetAncestors(id).Take(4).Select(GetShortName))}";
        }
        catch (ArgumentException)
        {
            return Language.Pick("closed program", "終了したアプリ");
        }
    }
}
