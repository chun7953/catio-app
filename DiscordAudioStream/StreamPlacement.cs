using System.Drawing;
using System.Windows.Forms;

using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiscordAudioStream;

/// <summary>Decides where the window of the stream is, and whether the user can see it.</summary>
internal sealed class StreamPlacement
{
    private readonly MainForm form;
    private HWND game;
    private Point? streamLocation;
    private bool peeking;
    private bool taskbarButtonHidden;
    private bool followingSize;
    // Where the stream was before minimizing the game. Null if the game is not minimized
    private Point? locationBeforeMinimizing;

    public StreamPlacement(MainForm form)
    {
        this.form = form;
    }

    /// <summary>Whether the stream is being displayed for a moment, although it should be hidden.</summary>
    public bool Peeking
    {
        get => peeking;
        set
        {
            peeking = value;
            Update();
            if (value)
            {
                form.Activate();
            }
        }
    }

    public bool IsHidden { get; private set; }

    /// <param name="gameWindow">Window that is being streamed. The stream can be hidden behind it.</param>
    /// <param name="location">Position where the stream is displayed if it is not hidden. Null to choose it automatically.</param>
    public void Prepare(HWND gameWindow, Point? location)
    {
        if (locationBeforeMinimizing is Point previous)
        {
            // The previous game was closed while it was minimized
            form.Location = previous;
            locationBeforeMinimizing = null;
        }
        game = gameWindow;
        streamLocation = location;
        peeking = false;
        SetHidden(Properties.Settings.Default.HideStreamWindow);
    }

    /// <summary>
    /// Discord can't stream minimized or invisible windows, and Windows stops drawing the ones that are outside of the
    /// screens (even if a pixel is inside). Windows that are covered by other windows are always drawn.
    /// </summary>
    public void SetHidden(bool hidden)
    {
        IsHidden = hidden;
        Update();
    }

    private bool IsGameMinimized => PInvoke.IsWindow(game) && PInvoke.IsIconic(game);

    /// <summary>Much faster than Update, so that the stream disappears at the same time as the game.</summary>
    public void FollowMinimizedGame()
    {
        if ((IsGameMinimized && !peeking) != locationBeforeMinimizing.HasValue)
        {
            Update();
        }
    }

    /// <summary>The window grows from its corner. Without this, it would be out of its place until the next Update.</summary>
    public void FollowSize()
    {
        // Moving it to a screen with another scale changes the size again
        if (!IsHidden || peeking || followingSize || !form.Controller.IsStreaming)
        {
            return;
        }
        followingSize = true;
        try
        {
            Update();
        }
        finally
        {
            followingSize = false;
        }
    }

    // There is nothing new to stream until the game is restored, so it doesn't matter that Windows stops drawing. Minimizing
    // the stream is not an option, because Discord could stop sharing it
    private void LeaveScreens()
    {
        bool minimized = form.WindowState == FormWindowState.Minimized;
        if (minimized)
        {
            _ = PInvoke.ShowWindow(form.HWnd(), SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        }
        locationBeforeMinimizing ??= form.Location;
        Point outside = GetLocationOutside(new Rectangle(locationBeforeMinimizing.Value, form.Size));
        if (form.Location != outside)
        {
            form.Location = outside;
        }
        if (minimized && taskbarButtonHidden)
        {
            TaskbarButton.SetVisible(form.Handle, false);
        }
    }

    // Next to the current screen, because the window would be resized if the closest screen had another scale
    private static Point GetLocationOutside(Rectangle window)
    {
        const int MARGIN = 20;
        Rectangle screen = Screen.FromRectangle(window).Bounds;
        Rectangle all = SystemInformation.VirtualScreen;
        Point[] candidates =
        {
            new(window.X, screen.Bottom + MARGIN),
            new(window.X, screen.Top - window.Height - MARGIN),
            new(screen.Right + MARGIN, window.Y),
            new(screen.Left - window.Width - MARGIN, window.Y),
            new(all.Right + MARGIN, window.Y),
        };
        return candidates.First(c => c.X > all.Right || !Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new Rectangle(c, window.Size))));
    }

    /// <summary>Must be called often, because the game can be moved.</summary>
    /// <param name="justShown">Windows adds the button of the taskbar when a window is displayed.</param>
    public void Update(bool justShown = false)
    {
        if (IsGameMinimized && !peeking)
        {
            LeaveScreens();
            return;
        }
        if (locationBeforeMinimizing is Point previous)
        {
            form.Location = previous;
            locationBeforeMinimizing = null;
        }
        bool hide = IsHidden && !peeking;
        Rectangle screens = SystemInformation.VirtualScreen;
        if (hide)
        {
            if (!taskbarButtonHidden)
            {
                // It will be displayed there again
                streamLocation ??= form.Location;
            }
            if (form.WindowState == FormWindowState.Minimized)
            {
                // The desktop button of Windows also minimizes the hidden windows, and the stream would freeze
                _ = PInvoke.ShowWindow(form.HWnd(), SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
                justShown = true;
            }
            Point hiddenLocation = GetHiddenLocation();
            if (form.Location != hiddenLocation)
            {
                form.Location = hiddenLocation;
            }
            form.SendStreamToBack();
        }
        else if (!screens.IntersectsWith(form.Bounds) || streamLocation.HasValue || taskbarButtonHidden)
        {
            form.Location = streamLocation ?? Screen.PrimaryScreen.WorkingArea.Location;
            // From now on, the user can move it
            streamLocation = null;
        }
        if (hide != taskbarButtonHidden || (hide && justShown))
        {
            taskbarButtonHidden = hide;
            TaskbarButton.SetVisible(form.Handle, !hide);
        }
    }

    // Centered behind the game, but never outside of its screen
    private Point GetHiddenLocation()
    {
        if (!PInvoke.IsWindow(game) || PInvoke.IsIconic(game))
        {
            return form.Location;
        }
        Rectangle cover;
        try
        {
            cover = WindowGeometry.GetFrameBounds(game);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // It has just been closed
            return form.Location;
        }
        Rectangle screen = Screen.FromRectangle(cover).Bounds;
        Rectangle visible = WindowGeometry.GetFrameBounds(form.HWnd());
        if (visible.Width > screen.Width || visible.Height > screen.Height)
        {
            // A stream of 1080p only fits in a screen of the same size without the title bar and the borders. The picture must
            // be completely inside, otherwise the graphics card can't draw it directly
            visible = form.RectangleToScreen(form.ClientRectangle);
        }
        int x = Clamp(cover.X + (cover.Width - visible.Width) / 2, screen.X, screen.Right - visible.Width);
        int y = Clamp(cover.Y + (cover.Height - visible.Height) / 2, screen.Y, screen.Bottom - visible.Height);
        // Windows adds borders, some of them are invisible
        return new Point(x - (visible.X - form.Location.X), y - (visible.Y - form.Location.Y));
    }

    private static int Clamp(int value, int min, int max)
    {
        return Math.Max(min, Math.Min(value, max));
    }
}
