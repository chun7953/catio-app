using System.Drawing;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>Finds the taskbar, even if Windows hides it automatically (then it isn't excluded from the working area).</summary>
internal static class Taskbar
{
    // The main one, and the ones of the other screens
    private static readonly string[] classes = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    /// <returns>Where the taskbar starts now. The bottom of the screen if it is hidden, null if there is no taskbar there.</returns>
    public static int? GetTop(Rectangle screen)
    {
        foreach (string name in classes)
        {
            HWND window = HWND.Null;
            while (!(window = PInvoke.FindWindowEx(HWND.Null, window, name, null)).IsNull)
            {
                if (PInvoke.IsWindowVisible(window) && PInvoke.GetWindowRect(window, out RECT rect) && IsAtBottom(rect, screen))
                {
                    return Math.Min(rect.top, screen.Bottom);
                }
            }
        }
        return null;
    }

    private static bool IsAtBottom(RECT taskbar, Rectangle screen)
    {
        // While it is hidden, most of it is outside of the screen
        bool sameScreen = taskbar.left < screen.Right && taskbar.right > screen.Left && taskbar.top > screen.Top && taskbar.top <= screen.Bottom;
        return sameScreen && taskbar.bottom >= screen.Bottom && taskbar.right - taskbar.left > screen.Width / 2;
    }
}
