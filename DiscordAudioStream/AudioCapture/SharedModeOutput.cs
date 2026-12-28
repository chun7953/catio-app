using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Plays audio on a device, and lets Windows convert it to the format of the device (such as the 16 channels of
/// VB-CABLE). If the device stops working, it is opened again until the output is stopped.
/// </summary>
internal sealed class SharedModeOutput : IWavePlayer
{
    private const int BUFFER_MS = 60;
    private const int POLL_MS = 20;
    private const int RETRY_MS = 1000;
    private const uint AUTOCONVERTPCM = 0x80000000;
    private const uint SRC_DEFAULT_QUALITY = 0x08000000;

    private readonly string? deviceId;
    private readonly ManualResetEvent stop = new(false);
    private IWaveProvider? provider;
    private Thread? thread;

    /// <summary>Use null for the default device.</summary>
    public SharedModeOutput(string? deviceId)
    {
        this.deviceId = deviceId;
    }

#pragma warning disable CS0067 // Never stops on its own
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;
#pragma warning restore CS0067

    public PlaybackState PlaybackState => thread == null ? PlaybackState.Stopped : PlaybackState.Playing;

    public WaveFormat? OutputWaveFormat => provider?.WaveFormat;

    public float Volume
    {
        get => 1;
        set => throw new NotSupportedException();
    }

    public void Init(IWaveProvider waveProvider)
    {
        provider = waveProvider;
    }

    public void Play()
    {
        if (thread != null)
        {
            return;
        }
        if (provider == null)
        {
            throw new InvalidOperationException("Must call Init() first");
        }
        _ = stop.Reset();
        thread = new(() => Run(provider)) { IsBackground = true, Name = "Audio output", Priority = ThreadPriority.AboveNormal };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public void Pause()
    {
        throw new NotSupportedException();
    }

    public void Stop()
    {
        _ = TryStop();
    }

    public void Dispose()
    {
        // Don't dispose the event if the thread is still using it, the exception would close the program
        if (TryStop())
        {
            stop.Dispose();
        }
    }

    /// <returns>False if Windows is not answering, so the thread will end later.</returns>
    private bool TryStop()
    {
        _ = stop.Set();
        bool stopped = thread == null || thread.Join(1000);
        if (stopped)
        {
            thread = null;
        }
        return stopped;
    }

    private void Run(IWaveProvider source)
    {
        ThreadLoads.Register("Audio output");
        do
        {
            try
            {
                PlayUntilStopped(source);
                return;
            }
            catch (Exception e)
            {
                Logger.Log("Audio output interrupted, trying again:");
                Logger.Log(e);
            }
        }
        while (!stop.WaitOne(RETRY_MS));
    }

    private void PlayUntilStopped(IWaveProvider source)
    {
        using MMDeviceEnumerator enumerator = new();
        using MMDevice device = deviceId == null
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : enumerator.GetDevice(deviceId);
        using AudioClient client = device.AudioClient;
        AudioClientStreamFlags flags = unchecked((AudioClientStreamFlags)(AUTOCONVERTPCM | SRC_DEFAULT_QUALITY));
        client.Initialize(AudioClientShareMode.Shared, flags, BUFFER_MS * 10_000L, 0, source.WaveFormat, Guid.Empty);
        AudioRenderClient render = client.AudioRenderClient;
        int bufferFrames = client.BufferSize;
        int frameSize = source.WaveFormat.BlockAlign;
        byte[] data = new byte[bufferFrames * frameSize];

        bool started = false;
        do
        {
            int frames = bufferFrames - client.CurrentPadding;
            if (frames > 0)
            {
                int read = source.Read(data, 0, frames * frameSize);
                Marshal.Copy(data, 0, render.GetBuffer(frames), read);
                render.ReleaseBuffer(frames, read == 0 ? AudioClientBufferFlags.Silent : AudioClientBufferFlags.None);
            }
            if (!started)
            {
                client.Start();
                started = true;
            }
        }
        while (!stop.WaitOne(POLL_MS));
        client.Stop();
    }
}
