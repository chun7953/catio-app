using System.Drawing;

using DiscordAudioStream.VideoCapture;
using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiscordAudioStream;

/// <summary>The programs that can be selected as the mascot. Asking Windows for them is slow, so do it in the background.</summary>
internal static class CompanionList
{
    public sealed record Program(string File, string Name, bool IsLikely);

    private const int MIN_SIZE = 8;

    // Parts of Windows, and programs that always have a window over the others
    private static readonly HashSet<string> ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "textinputhost", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "searchui",
        "applicationframehost", "systemsettings", "taskmgr", "lockapp", "widgets", "widgetboard", "gamebar", "gamebarftserver", "ctfmon", "msedgewebview2",
        "nvidia overlay", "nvidia share", "discord", "discordptb", "discordcanary", "obs64", "obs32", "catio", "catiogeneral",
    };

    /// <summary>The ones that have a window like those of the mascots are first.</summary>
    public static IReadOnlyList<Program> Find()
    {
        Dictionary<string, Program> found = new(StringComparer.OrdinalIgnoreCase);
        foreach ((HWND window, uint process) in GetOverlays())
        {
            Add(WindowList.GetProcessFilename(process, ""), GetTitle(window), isLikely: true);
        }
        foreach ((_, string title, string file) in WindowList.GetAll())
        {
            Add(file, title, isLikely: false);
        }
        return found.Values.OrderByDescending(p => p.IsLikely).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        void Add(string file, string title, bool isLikely)
        {
            if (!CanBeSelected(file) || found.ContainsKey(file))
            {
                return;
            }
            string name = Companion.GetName(file, title);
            if (!CompanionNames.IsInstaller(file, name))
            {
                found[file] = new(file, name, isLikely);
            }
        }
    }

    public static bool CanBeSelected(string file)
    {
        // The path isn't known if Windows doesn't allow reading it
        return Path.IsPathRooted(file) && !ignored.Contains(Path.GetFileNameWithoutExtension(file));
    }

    public static HashSet<uint> FindOverlayProcesses()
    {
        return new(GetOverlays().Select(o => o.Process));
    }

    /// <summary>Whether clicks go through it, or it stays over the others. The picture tells if it is really a mascot.</summary>
    public static bool IsOverlay(HWND window)
    {
        if (!PInvoke.IsWindowVisible(window) || PInvoke.IsIconic(window))
        {
            return false;
        }
        WINDOW_EX_STYLE style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        WINDOW_EX_STYLE wanted = WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_TOPMOST;
        return (style & wanted) != 0 && !IsCloaked(window);
    }

    private static bool IsCloaked(HWND window)
    {
        return PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, out BOOL cloaked).Succeeded && cloaked;
    }

    private static List<(HWND Window, uint Process)> GetOverlays()
    {
        uint ownProcess = PInvoke.GetCurrentProcessId();
        List<(HWND, uint)> result = new();
        _ = PInvoke.EnumWindows(
            (window, parameter) =>
            {
                uint process = WindowGeometry.GetProcessId(window);
                if (process != ownProcess && IsOverlay(window)
                    && PInvoke.GetWindowRect(window, out RECT area) && area.Width >= MIN_SIZE && area.Height >= MIN_SIZE)
                {
                    result.Add((window, process));
                }
                return true;
            },
            IntPtr.Zero
        );
        return result;
    }

    private static string GetTitle(HWND window)
    {
        int length = PInvoke.GetWindowTextLength(window);
        return length == 0 ? "" : PInvoke.GetWindowText(window, length + 1);
    }
}
