using System.Drawing;
using System.Windows.Forms;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>
/// Closes a menu when the user clicks something else. Windows Forms only does it if the menu received the focus, but
/// Windows doesn't always allow it (for example, while a game is being used).
/// </summary>
internal sealed class MenuCloser : IDisposable
{
    private const int CHECK_INTERVAL_MS = 50;

    private static readonly Keys[] buttons = { Keys.LButton, Keys.RButton, Keys.MButton };

    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = CHECK_INTERVAL_MS };
    private bool hadFocus;

    public MenuCloser(ContextMenuStrip menu)
    {
        this.menu = menu;
        menu.Opened += (sender, e) =>
        {
            hadFocus = false;
            // Ignore the click that has opened the menu
            _ = AnyButtonPressed();
            timer.Start();
        };
        menu.Closed += (sender, e) => timer.Stop();
        timer.Tick += (sender, e) => CloseIfNeeded();
    }

    public void Dispose()
    {
        timer.Dispose();
    }

    private void CloseIfNeeded()
    {
        bool clickedOutside = AnyButtonPressed() && PInvoke.GetCursorPos(out Point cursor) && !IsOwnWindow(PInvoke.WindowFromPoint(cursor));
        // Clicks in the programs that are running as administrator can't be detected, but they receive the focus
        bool hasFocus = IsOwnWindow(PInvoke.GetForegroundWindow());
        if (clickedOutside || (hadFocus && !hasFocus))
        {
            menu.Close(ToolStripDropDownCloseReason.AppFocusChange);
        }
        hadFocus = hasFocus;
    }

    private static bool AnyButtonPressed()
    {
        bool pressed = false;
        foreach (Keys button in buttons)
        {
            // Not zero if it's being pressed, or if it has been pressed since the last time
            pressed |= PInvoke.GetAsyncKeyState((int)button) != 0;
        }
        return pressed;
    }

    private static bool IsOwnWindow(HWND window)
    {
        _ = PInvoke.GetWindowThreadProcessId(window, out uint processId);
        return processId == PInvoke.GetCurrentProcessId();
    }
}
