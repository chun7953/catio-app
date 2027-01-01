using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using CustomComponents;

using DiscordAudioStream.VideoCapture;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiscordAudioStream;

public partial class MainForm : Form
{
    private readonly bool darkMode;
    private readonly Size defaultWindowSize;
    private readonly Size defaultPreviewSize;
    private readonly bool justUpdated;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed in the Disposed event")]
    private ResidentMode? resident;
    private bool withoutFocus;
    private bool exiting;
    private bool sentToBack;

    public MainForm(bool darkMode, bool justUpdated)
    {
        this.justUpdated = justUpdated;
        withoutFocus = true;
        Logger.Log("Initializing MainForm. darkMode = " + darkMode);
        ShowMessage.UseDarkTheme = darkMode;

        Controller = new(this);

        this.darkMode = darkMode;
        if (darkMode)
        {
            HandleCreated += new(DarkThemeManager.FormHandleCreated);
        }

        InitializeComponent();
        if (Edition.IsGeneral)
        {
            // Until the one of the mascot is known
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        if (darkMode)
        {
            ForeColor = Color.White;
            BackColor = DarkThemeManager.DarkBackColor;
        }

        // The form must be shown once in order to be initialized
        Opacity = 0;

        gpuView.Paint += (_, _) => Controller.RepeatFrame();
        Controls.Add(gpuView);
        LocationChanged += (_, _) => Controller.RefreshGpuWindow();
        SizeChanged += (_, _) =>
        {
            Controller.Placement.FollowSize();
            Controller.RefreshGpuWindow();
        };

        defaultWindowSize = Size;
        defaultPreviewSize = previewBox.Size;
    }

    public MainController Controller { get; }

    // Displays the frames that are already in the video memory. It is placed over previewBox
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "It is disposed with the other controls of the form")]
    private readonly CustomComponents.GpuView gpuView = new() { Visible = false, Size = new Size(1, 1), Margin = Padding.Empty };
    private volatile bool gpuViewVisible;

    internal bool GpuViewVisible => gpuViewVisible;

    internal IntPtr GpuViewHandle => gpuView.Handle;

    /// <summary>Windows discards what the graphics card paints outside of the screens.</summary>
    internal bool IsInsideScreens
    {
        get
        {
            Rectangle area = RectangleToScreen(ClientRectangle);
            int visible = Screen.AllScreens.Select(screen => Rectangle.Intersect(screen.Bounds, area)).Sum(part => part.Width * part.Height);
            return visible >= area.Width * area.Height;
        }
    }

    internal void ShowGpuView(Size size)
    {
        InvokeOnUI.RunAsync(() =>
        {
            if (IsDisposed || !Controller.IsStreaming)
            {
                return;
            }
            gpuView.Bounds = new Rectangle(Point.Empty, size);
            gpuView.Visible = true;
            gpuView.BringToFront();
            gpuViewVisible = true;
            OutputImage = null;
            // What was displayed until now is lost
            Controller.RepeatFrame();
        });
    }

    private void HideGpuView()
    {
        gpuView.Visible = false;
        gpuViewVisible = false;
    }

    internal Bitmap? OutputImage
    {
        get => previewBox.Image as Bitmap;
        private set
        {
            Image? old = previewBox.Image;
            previewBox.Image = value;
            old?.Dispose();
        }
    }

    protected override bool ShowWithoutActivation => withoutFocus;

    // INTERNAL METHODS (called from resident mode)

    internal void ShowWithoutFocus()
    {
        if (!Visible)
        {
            withoutFocus = true;
            Show();
            withoutFocus = false;
        }
    }

    /// <summary>The user has opened the program, but it was already running.</summary>
    internal void OpenedAgain()
    {
        resident?.ShowHowToUse();
    }

    /// <summary>Explain where the program is after starting hidden.</summary>
    internal bool ShowTrayHint { get; init; }

    internal bool JustInstalled { get; init; }

    internal bool UpdateFailed { get; init; }

    /// <summary>Move the stream behind all other windows. Unlike a minimized window, it can still be captured.</summary>
    internal void SendStreamToBack()
    {
        SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        PInvoke.SetWindowPos(this.HWnd(), HWND.HWND_BOTTOM, 0, 0, 0, 0, flags).AssertSuccess("SetWindowPos failed");
    }

    internal void ShowAbout()
    {
        Controller.ShowAboutForm(darkMode);
    }

    internal void HideToTray()
    {
        Hide();
    }

    /// <summary>If not null, the program must be started again after closing the form.</summary>
    internal string? RestartArguments { get; private set; }

    internal void Restart()
    {
        RestartArguments = "--updated --tray";
        Exit();
    }

    internal void Exit()
    {
        exiting = true;
        if (Controller.IsStreaming)
        {
            _ = Controller.Stop();
        }
        Controller.WaitForAudio();
        if (RestartArguments == null && resident != null)
        {
            ResidentMode.ReleaseCat();
        }
        Close();
    }

    // INTERNAL METHODS (called from controller)

    internal void SetPreviewUISize(Size newSize)
    {
        if (InvokeRequired)
        {
            InvokeOnUI.RunAsync(() => previewBox.Size = newSize);
        }
        else
        {
            previewBox.Size = newSize;
        }
    }

    internal void EnableStreamingUI(bool streaming)
    {
        // Autosize the form only while streaming
        AutoSize = streaming;

        if (streaming)
        {
            Text = Properties.Settings.Default.StreamTitle;
        }
        else
        {
            HideGpuView();
            // The next stream must not start with the last picture of this one
            OutputImage = null;
            Size = defaultWindowSize;
            previewBox.Size = defaultPreviewSize;
            CenterToScreen();
            Text = BuildInfo.APP_NAME;
        }
    }

    internal void UpdatePreview(Bitmap newImage, bool forceRefresh)
    {
        // This method is called in a worker thread, redraw the previewBox in the UI thread.
        // If needed, trigger a full redraw of the form, but do it in the worker thread to reduce
        // the load on the UI thread.
        HWND formHandle = InvokeOnUI.RunSync(() =>
        {
            if (IsDisposed || !Controller.IsStreaming)
            {
                // It was captured before closing the stream
                newImage.Dispose();
            }
            else
            {
                OutputImage = newImage;
                HideGpuView();
                FrameStats.FrameDisplayed(newImage.Tag as double?, direct: false);
            }
            return this.HWnd();
        });
        if (forceRefresh)
        {
            // Windows only refreshes the part of the window that is shown to the user. Therefore, if this
            // window is partially off-screen, it won't be streamed correctly in Discord.
            // Use PrintWindow to send a WM_PRINT to our own window handle, forcing a complete redraw.
            // It can fail while the window is being closed, and there will be another frame soon.
            _ = PInvoke.PrintWindow(formHandle, (HDC)IntPtr.Zero, 0);
        }
    }

    // EVENTS

    private async void MainForm_Shown(object sender, EventArgs e)
    {
        ShowMessage.ParentWindow = this;
        // Wait for the black theme to be applied to avoid flashes
        await Task.Delay(100).ConfigureAwait(true);
        Controller.Init();

        VisibleChanged += (_, _) => Controller.PauseCapture(!Visible);
        resident = new(this);
        Disposed += (_, _) => resident.Dispose();
        previewBox.ContextMenuStrip = resident.Menu;
        gpuView.ContextMenuStrip = resident.Menu;
        Controller.StartResidentMode(resident);
        resident.StartUpdates(justUpdated, UpdateFailed);
        Hide();
        Opacity = 1;
        withoutFocus = false;
        if (JustInstalled)
        {
            resident.ShowInstalled();
        }
        if (ShowTrayHint)
        {
            resident.ShowHowToUse();
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_MINIMIZE = 0xF020;
        // Windows doesn't draw minimized windows, the stream would freeze
        if (m.Msg == WM_SYSCOMMAND && (m.WParam.ToInt64() & 0xFFF0) == SC_MINIMIZE && Controller.IsStreaming)
        {
            // Clicking the taskbar button of the active window also minimizes it, so the second click must display it
            if (sentToBack)
            {
                sentToBack = false;
                BringToFront();
            }
            else
            {
                sentToBack = true;
                SendStreamToBack();
            }
            return;
        }
        base.WndProc(ref m);

        const int WM_GETMINMAXINFO = 0x0024;
        if (m.Msg == WM_GETMINMAXINFO)
        {
            // See SetBoundsCore
            const int MAX_TRACK_SIZE_OFFSET = 4 * 2 * sizeof(int);
            const int MIN_LIMIT = 4096;
            Marshal.WriteInt32(m.LParam, MAX_TRACK_SIZE_OFFSET, Math.Max(MIN_LIMIT, Marshal.ReadInt32(m.LParam, MAX_TRACK_SIZE_OFFSET)));
            Marshal.WriteInt32(m.LParam, MAX_TRACK_SIZE_OFFSET + sizeof(int), Math.Max(MIN_LIMIT, Marshal.ReadInt32(m.LParam, MAX_TRACK_SIZE_OFFSET + sizeof(int))));
        }
    }

    // By default, a window can't be much larger than the screens, and the bottom of a stream of 1080p would be cut if there is
    // only one screen of the same size. Windows Forms has the same limit as Windows, and it can't be changed
    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        Size limit = SystemInformation.MaxWindowTrackSize;
        if (!IsHandleCreated || WindowState != FormWindowState.Normal || (width <= limit.Width && height <= limit.Height))
        {
            base.SetBoundsCore(x, y, width, height, specified);
        }
        else if (Bounds != new Rectangle(x, y, width, height))
        {
            SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
            _ = PInvoke.SetWindowPos(this.HWnd(), HWND.Null, x, y, width, height, flags);
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // Activating it again displays it
        sentToBack = false;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);

        if (e.CloseReason == CloseReason.WindowsShutDown)
        {
            return;
        }

        if (resident != null && !exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Controller.CloseToTray();
            if (!Visible)
            {
                resident.ShowFirstTimeHint();
            }
            return;
        }

        // MainController.Stop() returns false if the form has to be closed
        e.Cancel = Controller.Stop();
    }

    private void MainForm_KeyDown(object sender, KeyEventArgs e)
    {
        // The other shortcuts of the original program open or change the settings, which are now in the menu
        if (e.KeyData == Keys.Escape && Controller.IsStreaming)
        {
            Controller.Stop().AssertSuccess();
        }
    }
}
