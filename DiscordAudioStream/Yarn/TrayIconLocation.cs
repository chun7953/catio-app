using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using Windows.Win32.Foundation;

namespace DiscordAudioStream;

internal static class TrayIconLocation
{
    /// <summary>Must be called when the icon is clicked.</summary>
    /// <returns>Center of the icon, or the position of the cursor if Windows doesn't say where it is.</returns>
    public static Point Find(NotifyIcon icon)
    {
        Point cursor = Cursor.Position;
        // There is no public way to identify the icon
        const BindingFlags FLAGS = BindingFlags.Instance | BindingFlags.NonPublic;
        if (typeof(NotifyIcon).GetField("window", FLAGS)?.GetValue(icon) is not NativeWindow window
            || typeof(NotifyIcon).GetField("id", FLAGS)?.GetValue(icon) is not int id)
        {
            return cursor;
        }
        IconIdentifier identifier = new() { Size = Marshal.SizeOf<IconIdentifier>(), Window = window.Handle, Id = id };
        if (Shell_NotifyIconGetRect(ref identifier, out RECT rect) != 0)
        {
            return cursor;
        }
        Rectangle area = Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);
        // For the icons that are not in the taskbar, it could be the button that displays them
        return area.Contains(cursor) ? new(area.X + (area.Width / 2), area.Y + (area.Height / 2)) : cursor;
    }

    // CsWin32 can't generate this one, because it is different in each architecture
    [DllImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Shell_NotifyIconGetRect(ref IconIdentifier identifier, out RECT location);

    // NOTIFYICONIDENTIFIER
    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier
    {
        public int Size;
        public IntPtr Window;
        public int Id;
        public Guid Guid;
    }
}
