using System.Collections.Concurrent;
using System.Drawing;

using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32.Foundation;

namespace DiscordAudioStream.VideoCapture;

public class VideoCaptureManager : IDisposable
{
    public event Action? CaptureAborted;
    public event Func<bool>? ShouldClearStaleFrame;

    /// <summary>A new source could not be used. If there was an old one, it is still active.</summary>
    public event Action? SourceRejected;

    // Control framerate limit
    public int CaptureIntervalMs { get; private set; }

    /// <summary>
    /// While nothing is being displayed, the window is not captured. Otherwise, Windows would keep copying it to the video
    /// memory, and the game could be slower.
    /// </summary>
    public bool Paused
    {
        get => paused;
        set
        {
            if (value == paused)
            {
                return;
            }
            paused = value;
            _ = value ? resumed.Reset() : resumed.Set();
            new Thread(UpdateState).Start();
        }
    }
    private volatile bool paused = true;
    private readonly ManualResetEvent resumed = new(false);
    private volatile int framerate = 30;

    /// <summary>
    /// If not null, the frames are displayed directly in this window without moving them out of the video memory.
    /// If that is not possible, they are still sent to the queue.
    /// </summary>
    internal GpuTarget? GpuWindow { get => gpuWindow; set => gpuWindow = value; }
    private volatile GpuTarget? gpuWindow;
    private const int MAX_GPU_FAILURES = 3;
    private volatile int gpuFailures;
    private GpuPainter? gpuPainter;
    private GpuWindowOutput? gpuOutput;

    /// <summary>Called from the capture thread after displaying a frame in GpuWindow.</summary>
    public event Action<Size, double?>? FrameRendered;

    // Number of frames that are stored in the queue
    private const int LIMIT_QUEUE_SZ = 3;

    private readonly Thread captureThread;
    private readonly CancellationTokenSource captureThreadToken = new();

    // Device of gpuPainter, gpuOutput and the current source. Only used by the capture thread
    private SharpDX.Direct3D11.Device? gpuDevice;

    private readonly CaptureState captureState;
    private static readonly ConcurrentQueue<Bitmap> frameQueue = new();

    private static readonly AutoResetEvent frameReady = new(false);

    private WindowWithCatCapture? currentSource;
    private readonly object currentSourceLock = new();
    // The capture state has changed since currentSource was created
    private volatile bool sourceOutdated;

    /// <summary>It starts paused.</summary>
    public VideoCaptureManager(CaptureState captureState)
    {
        this.captureState = captureState;
        // Update the capture state in a separate thread to avoid deadlocks
        captureState.StateChanged += ReplaceSource;

        RefreshFramerate();
        captureThread = CreateCaptureThread();
        captureThread.Start();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        captureThreadToken.Cancel();
        captureThread.Join();
        lock (currentSourceLock)
        {
            // Nothing can create another one
            paused = true;
            currentSource?.Dispose();
            currentSource = null;
        }
        gpuOutput?.Dispose();
        gpuPainter?.Dispose();
        captureThreadToken.Dispose();
        resumed.Dispose();
    }

    public static Bitmap? GetNextFrame()
    {
        return frameQueue.TryDequeue(out Bitmap frame) ? frame : null;
    }

    /// <returns>False if there is no new frame after this time.</returns>
    public static bool WaitForFrame(int timeoutMs)
    {
        return !frameQueue.IsEmpty || frameReady.WaitOne(timeoutMs);
    }

    /// <summary>Must be called after changing the size or the framerate of the stream.</summary>
    public void RefreshQuality()
    {
        RefreshFramerate();
        // The captures are prepared for a framerate
        ReplaceSource();
    }

    private void ReplaceSource()
    {
        sourceOutdated = true;
        new Thread(UpdateState).Start();
    }

    private void RefreshFramerate()
    {
        framerate = Properties.Settings.Default.CaptureFramerate;
        CaptureIntervalMs = 1000 / framerate;
        Win10Capture.MaxWaitMs = CaptureIntervalMs * 6 / 10;
        Win10Capture.StreamFramerate = framerate;
    }

    private Thread CreateCaptureThread()
    {
        return new(CaptureThreadRun) { IsBackground = true, Name = "Capture Thread", Priority = ThreadPriority.AboveNormal };
    }

    private void CaptureThreadRun()
    {
        ThreadLoads.Register("Picture capture");
        int fps = Properties.Settings.Default.CaptureFramerate;
        Logger.EmptyLine();
        Logger.Log($"Creating Capture thread. Target framerate: {fps} FPS ({CaptureIntervalMs} ms)");
        FramePacer pacer = new();
        WindowWithCatCapture? abortedSource = null;

        WaitHandle[] resumedOrCancelled = { resumed, captureThreadToken.Token.WaitHandle };
        while (true)
        {
            _ = WaitHandle.WaitAny(resumedOrCancelled);
            WindowWithCatCapture? source = null;
            try
            {
                lock (currentSourceLock)
                {
                    source = currentSource;
                    // After aborting, wait until the source is replaced (or the program is closed)
                    if (source != null && source != abortedSource && !paused)
                    {
                        CaptureFrom(source);
                    }
                }
            }
            catch (Exception e)
            {
                Logger.EmptyLine();
                Logger.Log("Aborting capture due to exception.");
                Logger.Log(e);
                abortedSource = source;
                if (source != null)
                {
                    // Don't wait for it, the UI thread waits for this one when the program is closed
                    Report(source.WindowHandle, () => CaptureAborted?.Invoke());
                }
            }
            pacer.WaitForNextFrame(framerate);

            if (captureThreadToken.IsCancellationRequested)
            {
                Logger.Log("Capture thread got cancellation request, stopping.");
                break;
            }
        }
    }

    // If the user has already selected another window, the problems of the previous one don't matter
    private void Report(HWND window, Action action)
    {
        InvokeOnUI.RunAsync(() =>
        {
            if (!paused && captureState.WindowHandle == window)
            {
                action();
            }
        });
    }

    // Windows discards everything that is in the video memory when the graphics driver is updated or restarted
    private void CheckDevice(WindowWithCatCapture source)
    {
        SharpDX.Direct3D11.Device device = Win10Capture.SharedDevice;
        if (device == gpuDevice)
        {
            return;
        }
        if (gpuDevice != null)
        {
            gpuOutput?.Dispose();
            gpuOutput = null;
            gpuPainter?.Dispose();
            gpuPainter = null;
            gpuFailures = 0;
            source.Restart();
        }
        gpuDevice = device;
    }

    private void CaptureFrom(WindowWithCatCapture source)
    {
        CheckDevice(source);
        // It can change at any time, read it only once
        GpuTarget? target = gpuWindow;
        if (target != null && gpuFailures < MAX_GPU_FAILURES)
        {
            try
            {
                gpuPainter ??= new(Win10Capture.SharedDevice);
                if (source.RenderFrame(gpuPainter, frameSize => GetGpuOutput(target, frameSize)) is Size size)
                {
                    gpuFailures = 0;
                    FrameRendered?.Invoke(size, source.NewFrameTime);
                }
                return;
            }
            catch (Exception e) when (e is not InvalidOperationException)
            {
                Logger.EmptyLine();
                Logger.Log("Unable to display the frames directly, using the slower method.");
                Logger.Log(e);
                gpuFailures++;
            }
        }
        // Keep gpuOutput, it is usually needed again and Windows may refuse to create another one for the same window
        EnqueueFrame(source.CaptureFrame());
    }

    private GpuWindowOutput GetGpuOutput(GpuTarget target, Size size)
    {
        if (gpuOutput?.Target != target)
        {
            gpuOutput?.Dispose();
            gpuOutput = null;
            gpuOutput = new(Win10Capture.SharedDevice, target, size);
            Logger.Log("Displaying the frames directly from the video memory");
        }
        return gpuOutput!;
    }

    /// <summary>Must be called when the contents of GpuWindow are lost.</summary>
    public void RepeatFrame()
    {
        currentSource?.RepeatFrame();
    }

    private void UpdateState()
    {
        HWND window = HWND.Null;
        try
        {
            lock (currentSourceLock)
            {
                if (paused)
                {
                    currentSource?.Dispose();
                    currentSource = null;
                    return;
                }
                if (currentSource != null && !sourceOutdated)
                {
                    return;
                }
                sourceOutdated = false;
                // Don't dispose the old source until the new source is instantiated without errors
                WindowWithCatCapture? oldSource = currentSource;
                window = captureState.WindowHandle;
                currentSource = new(window, captureState.CapturingCursor);
                // The previous errors may have been temporary
                gpuFailures = 0;
                oldSource?.Dispose();
                // After a pause, never display the last frame of the previous window
                if (oldSource == null || (ShouldClearStaleFrame?.Invoke() ?? false))
                {
                    ClearStaleFrame(WindowGeometry.GetStreamSize(window), 0xFF101010);
                }
                Logger.Log("The capture has started");
            }
        }
        catch (Exception e)
        {
            Logger.EmptyLine();
            Logger.Log("CANNOT INSTANTIATE NEW SOURCE.");
            Logger.Log(e);
            Report(window, () => SourceRejected?.Invoke());
        }
    }

    private static void EnqueueFrame(Bitmap? frame)
    {
        // If there is no new content, avoid overwriting good frames
        if (frame == null)
        {
            return;
        }
        frameQueue.Enqueue(frame);
        _ = frameReady.Set();

        if (frameQueue.Count > LIMIT_QUEUE_SZ && frameQueue.TryDequeue(out Bitmap b))
        {
            b.Dispose();
        }
    }

    // It has the size of the next frames, otherwise the window of the stream would be resized twice
    private static void ClearStaleFrame(Size size, uint color)
    {
        if (size.IsEmpty)
        {
            size = new(1280, 720);
        }
        Bitmap bitmap = new(size.Width, size.Height);
        using Graphics g = Graphics.FromImage(bitmap);
        g.Clear(Color.FromArgb((int)color));
        EnqueueFrame(bitmap);
    }
}
