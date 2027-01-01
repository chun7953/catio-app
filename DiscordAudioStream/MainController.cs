using System.Drawing;

using DiscordAudioStream.AudioCapture;
using DiscordAudioStream.VideoCapture;
using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static")]
public class MainController : IDisposable
{
    public bool IsStreaming { get; private set; }

    private readonly MainForm form;
    private Size lastCapturedFrameSize = Size.Empty;
    // The threads that capture and draw can change the size at the same time
    private readonly object frameSizeLock = new();

    private VideoCaptureManager? videoCapture;
    private readonly CaptureState captureState = new();

    private AppAudio? appAudio;
    // The previous one, which may still be closing in the background
    private AppAudio? closingAudio;
    private const int LEVELS_INTERVAL_MS = 250;
    private readonly System.Windows.Forms.Timer levelsTimer = new() { Interval = LEVELS_INTERVAL_MS };

    public MainController(MainForm owner)
    {
        Placement = new(owner);
        form = owner;
        levelsTimer.Tick += (sender, e) => UpdateLevels();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            videoCapture?.Dispose();
            levelsTimer.Dispose();
            StopAppAudio();
            aboutBox?.Dispose();
        }
    }

    internal void Init()
    {
        CaptureResizer.SetScaleMode((ScaleMode)Properties.Settings.Default.ScaleIndex);
        captureState.CapturingCursor = Properties.Settings.Default.CaptureCursor;

        videoCapture = new(captureState);
        videoCapture.CaptureAborted += AbortCapture;
        videoCapture.SourceRejected += RejectSource;

        DrawThread drawThread = new(videoCapture);
        drawThread.PaintFrame += frame =>
        {
            _ = FollowFrameSize(frame.Size);
            form.UpdatePreview(frame, IsStreaming);
        };
        videoCapture.FrameRendered += (size, frameTime) =>
        {
            drawThread.FrameDisplayedDirectly();
            FrameStats.FrameDisplayed(frameTime, direct: true);
            if (FollowFrameSize(size) || !form.GpuViewVisible)
            {
                form.ShowGpuView(size);
            }
        };
        // Copy it in the UI thread, an image can't be used by two threads at the same time
        drawThread.CopyDisplayedFrame = () => InvokeOnUI.RunSync(() => form.OutputImage is Bitmap image ? new Bitmap(image)
            : lastCapturedFrameSize.IsEmpty ? null : new Bitmap(lastCapturedFrameSize.Width, lastCapturedFrameSize.Height));
        videoCapture.ShouldClearStaleFrame += () => drawThread.Paused;
        drawThread.Start();
    }

    private ResidentMode? resident;

    internal void StartResidentMode(ResidentMode residentMode)
    {
        resident = residentMode;
    }

    internal StreamPlacement Placement { get; }

    internal void RefreshGpuWindow()
    {
        if (videoCapture != null && IsStreaming)
        {
            // The slower method can draw the parts that are outside of the screens, see UpdatePreview
            bool canDisplay = Properties.Settings.Default.GpuDisplay && form.IsInsideScreens;
            videoCapture.GpuWindow = canDisplay ? new(form.GpuViewHandle) : null;
        }
    }

    internal void RepeatFrame()
    {
        videoCapture?.RepeatFrame();
    }

    internal void PauseCapture(bool paused)
    {
        if (videoCapture != null)
        {
            videoCapture.Paused = paused;
        }
    }

    /// <summary>Displays the stream without taking the focus away from the game.</summary>
    /// <returns>False if the stream could not be started.</returns>
    internal bool StartStreamForGame(HWND window, Point? location)
    {
        if (!WindowList.GetAll().Any(w => w.Handle == window))
        {
            return false;
        }
        captureState.WindowHandle = window;

        Placement.Prepare(window, location);
        form.ShowWithoutFocus();
        StartStream();
        Placement.Update(justShown: true);
        form.SendStreamToBack();
        return true;
    }

    /// <summary>The window that is being streamed, or null.</summary>
    internal HWND? StreamedWindow => IsStreaming ? captureState.WindowHandle : null;

    /// <summary>
    /// Streams another window without closing the one of Catio, so that Discord continues sharing it.
    /// </summary>
    internal void SwitchStreamedWindow(HWND window, Point? location)
    {
        Logger.EmptyLine();
        Logger.Log($"Switching the stream to another window ({window})");
        // Never mix the audio of a window with the picture of another one
        StopAppAudio();
        captureState.WindowHandle = window;
        Placement.Prepare(window, location);
        RefreshGpuWindow();
        StartAppAudio();
        GameVolume.Reset();
    }

    // The window that was streamed before is still visible, but the user has selected another one
    private void RejectSource()
    {
        if (resident != null && IsStreaming)
        {
            AbortCapture();
            resident.WarnAboutWindow();
        }
    }

    /// <summary>Called when the X button is pressed in resident mode.</summary>
    internal void CloseToTray()
    {
        if (IsStreaming)
        {
            _ = Stop();
        }
        else
        {
            form.HideToTray();
        }
    }

    // Called when the X button is pressed
    internal bool Stop()
    {
        bool cancel = false;
        if (IsStreaming)
        {
            cancel = true; // Do not close form
            if (resident != null)
            {
                resident.DismissRunningGames();
                // Hide before stopping, the settings are not needed
                form.HideToTray();
            }
            EndStream();
        }
        else
        {
            Logger.EmptyLine();
            Logger.Log("Close button pressed, stopping program.");
            videoCapture?.Dispose();
        }
        return cancel;
    }

    /// <returns>Whether the size is different from the one of the previous frame.</returns>
    private bool FollowFrameSize(Size size)
    {
        lock (frameSizeLock)
        {
            if (size == lastCapturedFrameSize)
            {
                return false;
            }
            lastCapturedFrameSize = size;
            SetPreviewSize(size);
            return true;
        }
    }

    // The first frame needs some time. If the window already has its size, it doesn't have to be moved when it arrives
    private void PreparePreviewSize()
    {
        Size size = WindowGeometry.GetStreamSize(captureState.WindowHandle);
        lock (frameSizeLock)
        {
            // If it's unknown, the first frame must change it, even if it's like the last one of the previous stream
            lastCapturedFrameSize = size;
            SetPreviewSize(size);
        }
    }

    private void SetPreviewSize(Size size)
    {
        // Nothing has been captured yet if it is empty
        if (IsStreaming && !size.IsEmpty)
        {
            form.SetPreviewUISize(size);
        }
    }

    private void RefreshPreviewSize()
    {
        Size size = InvokeOnUI.RunSync(() => form.OutputImage?.Size ?? lastCapturedFrameSize);
        SetPreviewSize(size);
    }

    private void StartStream()
    {
        Logger.EmptyLine();
        Logger.Log("START STREAM");
        StartAppAudio();
        GameVolume.Reset();
        CatVolume.Reset();
        levelsTimer.Start();

        form.EnableStreamingUI(true);
        IsStreaming = true;
        FrameStats.Reset();
        PreciseTimers.Enable();
        RefreshGpuWindow();
        PreparePreviewSize();
    }

    private void EndStream()
    {
        Logger.EmptyLine();
        Logger.Log("END STREAM");
        levelsTimer.Stop();
        PreciseTimers.Disable();
        if (videoCapture != null)
        {
            videoCapture.GpuWindow = null;
        }
        StopAppAudio();
        IsStreaming = false;
        form.EnableStreamingUI(false);
    }

    /// <summary>Only valid while streaming.</summary>
    internal uint GameProcessId { get; private set; }

    private unsafe void StartAppAudio()
    {
        uint processId = 0;
        _ = PInvoke.GetWindowThreadProcessId(captureState.WindowHandle, &processId);
        GameProcessId = processId;
        appAudio = new(processId, cat => InvokeOnUI.RunAsync(() => resident?.WarnAboutAudio(cat)));
        UpdateAppAudio();
    }

    /// <summary>Called regularly in resident mode.</summary>
    internal void UpdateAppAudio()
    {
        AppAudio? audio = appAudio;
        if (audio != null)
        {
            // Asking Windows for devices and processes is slow, the video would stutter if it was done in the UI thread
            _ = ThreadLoads.RunInBackground("Audio check", audio.Update);
        }
    }

    internal string DescribeAppAudio()
    {
        return appAudio?.Describe() ?? Language.Pick("  - The stream window is not open", "  - 配信用画面を出していません") + Environment.NewLine;
    }

    private void StopAppAudio()
    {
        if (appAudio != null)
        {
            appAudio.Dispose();
            closingAudio = appAudio;
            appAudio = null;
        }
    }

    /// <summary>
    /// Called before closing the program. If the audio is played on a muted monitor, it must stop before unmuting it.
    /// </summary>
    internal void WaitForAudio()
    {
        const int TIMEOUT_MS = 500;
        closingAudio?.WaitUntilClosed(TIMEOUT_MS);
    }

    /// <summary>What has been streamed in the last seconds.</summary>
    internal RecentPeak GameVolume { get; } = new();
    internal RecentPeak CatVolume { get; } = new();

    private void UpdateLevels()
    {
        if (appAudio != null)
        {
            GameVolume.Add(appAudio.TakePeak(cat: false));
            CatVolume.Add(appAudio.TakePeak(cat: true));
        }
    }

    private void AbortCapture()
    {
        // Hide before stopping, so that nothing else is streamed
        form.HideToTray();
        if (IsStreaming)
        {
            EndStream();
            resident?.StreamAborted(captureState.WindowHandle);
        }
    }

    private AboutForm? aboutBox;

    internal void ShowAboutForm(bool darkMode)
    {
        if (aboutBox == null)
        {
            // The main window is usually hidden, so this one must not depend on it
            aboutBox = new(darkMode) { StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, TopMost = true };
            aboutBox.FormClosed += (sender, e) => aboutBox = null;
            aboutBox.Show();
        }
        aboutBox.Activate();
    }

    internal void SetQuality(ScaleMode scale, int framerate)
    {
        CaptureResizer.SetScaleMode(scale);
        Properties.Settings.Default.ScaleIndex = (int)scale;
        Properties.Settings.Default.CaptureFramerate = framerate;
        videoCapture?.RefreshQuality();
        RefreshPreviewSize();
        Logger.Log($"Change quality: {scale}, {framerate} FPS");
    }

    internal void SetCapturingCursor(bool capturing)
    {
        captureState.CapturingCursor = capturing;
        Properties.Settings.Default.CaptureCursor = capturing;
    }

    internal void MoveWindow(Point newPosition)
    {
        form.Location = newPosition;
    }

    internal void RestartAudio()
    {
        if (!IsStreaming)
        {
            return;
        }
        StopAppAudio();
        StartAppAudio();
    }
}
