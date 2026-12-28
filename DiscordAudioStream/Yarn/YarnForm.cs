using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiscordAudioStream;

/// <summary>
/// Balls of yarn that roll out of the icon. Each one selects a window, and the selected one keeps turning until
/// it is pressed again.
/// They can't be pressed while they are rolling, so that nothing is changed by accident.
/// </summary>
internal sealed class YarnForm : Form
{
    private const int WS_EX_TOPMOST = 0x8;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_LAYERED = 0x80000;
    private const int WS_EX_NOACTIVATE = 0x8000000;
    private const int WM_MOUSEACTIVATE = 0x21;
    private const int MA_NOACTIVATE = 3;
    private const float DEFAULT_DPI = 96;

    private const int FRAME_INTERVAL_MS = 15;
    private const float ROLL_OUT_SECONDS = 0.75f;
    private const float ROLL_BACK_SECONDS = 0.35f;
    private const float DEGREES_PER_SECOND = 200;
    private const float FULL_TURN = 360;
    private const int SEARCH_INTERVAL_MS = 1000;
    private const int LEAVE_AFTER_MS = 4000;
    private const int LEAVE_AFTER_READING_MS = 30_000;
    private const int LEAVE_AFTER_SELECTING_MS = 1500;
    private const int MESSAGE_MS = 2500;
    // A double click must not start and stop the stream
    private const int PRESS_AGAIN_AFTER_MS = 1000;
    // The click that closes the list of windows must not press a ball too
    private const int PICKER_CLICK_MS = 100;
    // The click on the icon that closes them must not open them again
    private const int REOPEN_AFTER_MS = 500;

    private const int NEAR_MARGIN = 20;

    private readonly Func<HWND?> getSelectedWindow;
    private readonly Func<YarnTargets.Target, bool> select;
    private readonly Action stop;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = FRAME_INTERVAL_MS };
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private YarnPicture? picture;
    private YarnPicture.Pose? lastPose;
    private IReadOnlyList<YarnTargets.Target> targets = Array.Empty<YarnTargets.Target>();
    private bool searching;
    private long lastSearch;
    private long lastFrame;
    private long lastTimeNear;
    private long closedAt = -REOPEN_AFTER_MS;
    private bool leaving;
    private int leaveAfterMs = LEAVE_AFTER_MS;
    private bool hasSelected;
    private (int Ball, long Time) lastPress = (YarnPicture.NOTHING, 0);
    private float progress;
    // Replaced when something changes, because the poses are compared
    private float[] angles = new float[YarnPicture.COUNT];
    private int selected = YarnPicture.NOTHING;
    private int pressedBall = YarnPicture.NOTHING;
    private string message = "";
    private long messageUntil;

    // List of windows to assign one to an empty ball
    private readonly ContextMenuStrip picker = new();
    private readonly MenuCloser pickerCloser;
    private int pickerBall = YarnPicture.NOTHING;
    private long pickerClosedAt = -PICKER_CLICK_MS;

    /// <param name="getSelectedWindow">The window that is being streamed now, or null.</param>
    /// <param name="select">Called when a ball is pressed, returns whether it is being streamed now.</param>
    /// <param name="stop">Called when the ball that is being streamed is pressed.</param>
    public YarnForm(Func<HWND?> getSelectedWindow, Func<YarnTargets.Target, bool> select, Action stop)
    {
        this.getSelectedWindow = getSelectedWindow;
        this.select = select;
        this.stop = stop;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        timer.Tick += (sender, e) => NextFrame();
        pickerCloser = new(picker);
        picker.Closed += (sender, e) =>
        {
            pickerBall = YarnPicture.NOTHING;
            pickerClosedAt = clock.ElapsedMilliseconds;
            // The click that has closed it must not hide the balls
            _ = AnyButtonPressed();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            // Programs that share windows, such as Discord, don't list tool windows without a title
            CreateParams result = base.CreateParams;
            result.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            return result;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            pickerCloser.Dispose();
            picker.Dispose();
            picture?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Whether they are out of the icon, or coming out of it.</summary>
    public bool IsOut => Visible && !leaving;

    /// <summary>Must be called if the icon is not there anymore.</summary>
    public void RollBack()
    {
        if (IsOut)
        {
            StartLeaving();
        }
    }

    /// <param name="icon">Center of the icon that has been clicked.</param>
    /// <param name="zoom">In the guide they are larger, and wait longer.</param>
    public void Toggle(Point icon, float zoom = 1)
    {
        if (Visible && !leaving)
        {
            StartLeaving();
        }
        else if (clock.ElapsedMilliseconds - closedAt >= REOPEN_AFTER_MS)
        {
            Open(icon, zoom);
        }
    }

    private void StartLeaving()
    {
        leaving = true;
        picker.Close();
        closedAt = clock.ElapsedMilliseconds;
    }

    private void Open(Point position, float zoom = 1)
    {
        // If it was leaving, it comes back at the same place
        if (!Visible)
        {
            Rectangle screen = Screen.FromPoint(position).Bounds;
            int top = Math.Min(Taskbar.GetTop(screen) ?? screen.Bottom, Screen.FromPoint(position).WorkingArea.Bottom);
            // The icons that don't fit in the taskbar are in a small window above it
            int iconToTaskbar = Math.Max(0, position.Y - top);
            // Only to find out the scale of that screen
            Bounds = new(Clamp(position.X, screen.Left, screen.Right - 1), top - 1, 1, 1);
            float displayScale = PInvoke.GetDpiForWindow(this.HWnd()) / DEFAULT_DPI;
            picture?.Dispose();
            picture = new((displayScale > 0 ? displayScale : 1) * zoom, iconToTaskbar);
            leaveAfterMs = zoom > 1 ? LEAVE_AFTER_READING_MS : LEAVE_AFTER_MS;
            Size size = picture.Size;
            int left = position.X - (int)picture.Icon.X;
            Location = new(Clamp(left, screen.Left, screen.Right - size.Width), Math.Max(screen.Top, position.Y - (int)picture.Icon.Y));
            picture.MoveIcon(left - Location.X);
            progress = 0;
            angles = new float[YarnPicture.COUNT];
            selected = YarnPicture.NOTHING;
        }
        lastPose = null;
        leaving = false;
        hasSelected = false;
        pressedBall = YarnPicture.NOTHING;
        message = "";
        lastFrame = clock.ElapsedMilliseconds;
        lastTimeNear = lastFrame;
        _ = AnyButtonPressed();
        _ = FindTargets();
        NextFrame();
        Show();
        // In front of the windows of the taskbar, but without taking the focus
        SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        _ = PInvoke.SetWindowPos(this.HWnd(), HWND.HWND_TOPMOST, 0, 0, 0, 0, flags);
        timer.Start();
    }

    private static int Clamp(int value, int min, int max)
    {
        return Math.Max(min, Math.Min(value, max));
    }

    private async Task FindTargets()
    {
        if (searching)
        {
            return;
        }
        searching = true;
        lastSearch = clock.ElapsedMilliseconds;
        try
        {
            targets = await ThreadLoads.RunInBackground("Yarn windows", YarnTargets.Find).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            Logger.Log("Failed to find the windows of the balls of yarn, trying again later:");
            Logger.Log(e);
        }
        finally
        {
            searching = false;
        }
    }

    private void NextFrame()
    {
        if (picture == null || IsDisposed)
        {
            return;
        }
        long now = clock.ElapsedMilliseconds;
        float seconds = Math.Min((now - lastFrame) / 1000f, 0.05f);
        lastFrame = now;
        if (now - lastSearch > SEARCH_INTERVAL_MS)
        {
            _ = FindTargets();
        }

        Point cursor = PointToClient(Cursor.Position);
        LeaveIfNotNeeded(cursor, now);
        progress = leaving ? Math.Max(0, progress - (seconds / ROLL_BACK_SECONDS)) : Math.Min(1, progress + (seconds / ROLL_OUT_SECONDS));
        if (leaving && progress <= 0)
        {
            Close();
            return;
        }
        HWND? window = getSelectedWindow();
        selected = window == null ? YarnPicture.NOTHING : targets.ToList().FindIndex(t => !t.Window.IsNull && t.Window == window);
        TurnBalls(seconds);

        int hovered = !CanBePressed ? YarnPicture.NOTHING : pickerBall >= 0 ? pickerBall : picture.FindBall(cursor);
        bool usable = hovered >= 0 && (GetTarget(hovered).State == YarnTargets.State.Ready || NeedsWindow(hovered));
        Display(new(progress, angles, usable ? hovered : YarnPicture.NOTHING, GetEmptyBalls(), CanBePressed ? GetLabel(hovered, now) : "", IsLabelOfSelected(hovered, now) != Properties.Settings.Default.InvertYarnLabels));
    }

    private bool CanBePressed => progress >= 1 && !leaving;

    private void LeaveIfNotNeeded(Point cursor, long now)
    {
        if (leaving)
        {
            return;
        }
        if (pickerBall >= 0)
        {
            lastTimeNear = now;
            return;
        }
        if (AnyButtonPressed() && PInvoke.WindowFromPoint(Cursor.Position) != this.HWnd())
        {
            StartLeaving();
            return;
        }
        RectangleF area = picture!.Area;
        area.Inflate(NEAR_MARGIN, NEAR_MARGIN);
        if (progress < 1 || area.Contains(cursor))
        {
            lastTimeNear = now;
        }
        else if (now - lastTimeNear > (hasSelected ? LEAVE_AFTER_SELECTING_MS : leaveAfterMs))
        {
            StartLeaving();
        }
    }

    // The selected one turns, and the others stop when they are as they were at the beginning
    private void TurnBalls(float seconds)
    {
        float[] result = new float[angles.Length];
        for (int i = 0; i < result.Length; i++)
        {
            float next = angles[i] + (seconds * DEGREES_PER_SECOND);
            bool turning = i == selected && CanBePressed && GetTarget(i).State == YarnTargets.State.Ready;
            result[i] = turning ? next % FULL_TURN : angles[i] > 0 && next < FULL_TURN ? next : 0;
        }
        if (!result.SequenceEqual(angles))
        {
            angles = result;
        }
    }

    private YarnTargets.Target GetTarget(int ball)
    {
        return ball < targets.Count ? targets[ball] : YarnTargets.Target.Empty;
    }

    private int GetEmptyBalls()
    {
        // Until the first search ends, don't display all of them as empty
        return targets.Select((target, i) => target.State == YarnTargets.State.Ready ? 0 : 1 << i).Sum();
    }

    private bool IsLabelOfSelected(int hovered, long now)
    {
        return selected >= 0 && now >= messageUntil && (hovered < 0 || hovered == selected);
    }

    private string GetLabel(int hovered, long now)
    {
        if (now < messageUntil && message.Length > 0)
        {
            return message;
        }
        if (hovered < 0)
        {
            return selected >= 0 ? GetTarget(selected).Title
                : targets.All(t => t.State == YarnTargets.State.Empty) ? Language.Pick("Press a ball to select a window", "毛糸玉を押すと画面を登録できます")
                : Language.Pick("Press a ball to switch", "毛糸玉を押すと切り替わります");
        }
        YarnTargets.Target target = GetTarget(hovered);
        return target.State switch
        {
            YarnTargets.State.Empty => Language.Pick("Empty (press to assign)", "空き（押して登録）"),
            YarnTargets.State.Minimized => Language.Pick("Minimized: ", "最小化中: ") + target.Title,
            YarnTargets.State.NotFound => Language.Pick("Not open: ", "開いていません: ") + target.Title,
            YarnTargets.State.Ambiguous => Language.Pick("Press to select the window again: ", "押して登録し直してください: ") + target.Title,
            _ => target.Title,
        };
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        bool closedPicker = clock.ElapsedMilliseconds - pickerClosedAt < PICKER_CLICK_MS;
        pressedBall = e.Button == MouseButtons.Left && CanBePressed && !closedPicker ? picture!.FindBall(e.Location) : YarnPicture.NOTHING;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int ball = pressedBall;
        pressedBall = YarnPicture.NOTHING;
        if (e.Button != MouseButtons.Left || ball < 0 || !CanBePressed || picture!.FindBall(e.Location) != ball)
        {
            return;
        }
        long now = clock.ElapsedMilliseconds;
        if (ball == lastPress.Ball && now - lastPress.Time < PRESS_AGAIN_AFTER_MS)
        {
            return;
        }
        lastPress = (ball, now);
        if (pickerBall >= 0)
        {
            picker.Close();
            return;
        }
        if (NeedsWindow(ball))
        {
            _ = ShowPicker(ball, Cursor.Position);
            return;
        }
        YarnTargets.Target target = GetTarget(ball);
        if (!target.Window.IsNull && target.Window == getSelectedWindow())
        {
            stop();
            hasSelected = true;
            return;
        }
        // It may have been closed or minimized since the last search
        if (target.State != YarnTargets.State.Ready || !PInvoke.IsWindow(target.Window) || PInvoke.IsIconic(target.Window))
        {
            return;
        }
        Select(target);
    }

    private void Select(YarnTargets.Target target)
    {
        if (select(target))
        {
            hasSelected = true;
        }
        else
        {
            message = Language.Pick("Could not switch to this window", "この画面には切り替えられませんでした");
            messageUntil = clock.ElapsedMilliseconds + MESSAGE_MS;
        }
    }

    // Until the first search ends, it isn't known which ones are empty
    private bool NeedsWindow(int ball)
    {
        return ball < targets.Count && targets[ball].State is YarnTargets.State.Empty or YarnTargets.State.Ambiguous;
    }

    private async Task ShowPicker(int ball, Point location)
    {
        pickerBall = ball;
        try
        {
            List<MenuLists.GameWindow> windows = await ThreadLoads.RunInBackground("Yarn windows", () => MenuLists.GetWindows().ToList()).ConfigureAwait(true);
            if (IsDisposed || !CanBePressed)
            {
                pickerBall = YarnPicture.NOTHING;
                return;
            }
            // Each window only needs one ball
            _ = windows.RemoveAll(w => targets.Any(t => t.Window == w.Handle));
            FillPicker(ball, windows);
            picker.Show(location, ToolStripDropDownDirection.AboveRight);
        }
        catch (Exception e)
        {
            pickerBall = YarnPicture.NOTHING;
            Logger.Log("Failed to display the windows for the empty ball of yarn:");
            Logger.Log(e);
        }
    }

    private void FillPicker(int ball, List<MenuLists.GameWindow> windows)
    {
        while (picker.Items.Count > 0)
        {
            picker.Items[0].Dispose();
        }
        string header = windows.Count > 0
            ? Language.Pick("Select the window to stream:", "映す画面を選んでください:")
            : Language.Pick("Open the window that you want to stream, and press the ball again", "映したい画面を開いてから、もう一度押してください");
        _ = picker.Items.Add(new ToolStripMenuItem(header) { Enabled = false });
        foreach (MenuLists.GameWindow window in windows)
        {
            ToolStripMenuItem item = new(ResidentMode.GetShortTitle(window.Title)) { ToolTipText = window.Filename };
            item.Click += (sender, e) => Assign(ball, window);
            _ = picker.Items.Add(item);
        }
    }

    private void Assign(int ball, MenuLists.GameWindow window)
    {
        YarnTargets.Assign(ball, window.Handle, window.Filename, window.Title);
        YarnTargets.State state = PInvoke.IsIconic(window.Handle) ? YarnTargets.State.Minimized : YarnTargets.State.Ready;
        YarnTargets.Target target = new(state, window.Handle, window.Title, window.Filename);
        // Don't wait until the next search
        targets = Enumerable.Range(0, YarnTargets.COUNT).Select(i => i == ball ? target : GetTarget(i)).ToList();
        lastPress = (ball, clock.ElapsedMilliseconds);
        if (state == YarnTargets.State.Ready)
        {
            Select(target);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE)
        {
            // The game must keep receiving the keyboard
            m.Result = (IntPtr)MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    private new void Close()
    {
        timer.Stop();
        Hide();
        // They are not needed most of the time, don't use memory
        picture?.Dispose();
        picture = null;
    }

    private unsafe void Display(YarnPicture.Pose pose)
    {
        if (pose == lastPose)
        {
            return;
        }
        lastPose = pose;
        using Bitmap bitmap = picture!.Draw(pose);
        HDC screen = PInvoke.GetDC(HWND.Null);
        HDC memory = PInvoke.CreateCompatibleDC(screen);
        HGDIOBJ image = (HGDIOBJ)bitmap.GetHbitmap(Color.FromArgb(0));
        HGDIOBJ previous = PInvoke.SelectObject(memory, image);
        try
        {
            Point location = Location;
            Point origin = Point.Empty;
            SIZE size = new() { cx = bitmap.Width, cy = bitmap.Height };
            BLENDFUNCTION blend = new() { BlendOp = (byte)PInvoke.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = (byte)PInvoke.AC_SRC_ALPHA };
            if (!PInvoke.UpdateLayeredWindow(this.HWnd(), screen, &location, &size, memory, &origin, new COLORREF(0), &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA))
            {
                Logger.Log("Failed to draw the balls of yarn");
            }
        }
        finally
        {
            _ = PInvoke.SelectObject(memory, previous);
            _ = PInvoke.DeleteObject(image);
            _ = PInvoke.DeleteDC(memory);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    private static bool AnyButtonPressed()
    {
        bool left = PInvoke.GetAsyncKeyState((int)Keys.LButton) != 0;
        bool right = PInvoke.GetAsyncKeyState((int)Keys.RButton) != 0;
        return left || right;
    }
}
