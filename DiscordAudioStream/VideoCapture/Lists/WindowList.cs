using System.Diagnostics;
using System.Runtime.InteropServices;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Threading;

namespace DiscordAudioStream.VideoCapture;

internal static class WindowList
{
    private const char HASH_SEPARATOR = '|';

    /// <summary>Visible windows of all the other programs.</summary>
    public static IReadOnlyList<(HWND Handle, string Title, string Filename)> GetAll()
    {
        HWND shellWindow = PInvoke.GetShellWindow();
        using Process currentProcess = Process.GetCurrentProcess();
        HWND ownWindow = (HWND)currentProcess.MainWindowHandle;
        List<(HWND, string, string)> windows = new();

        PInvoke.EnumWindows(
            // Called for each top-level window
            (hWnd, lParam) =>
            {
                if (hWnd == shellWindow || hWnd == ownWindow)
                {
                    return true;
                }

                // Ignore windows without WS_VISIBLE
                if (!PInvoke.IsWindowVisible(hWnd))
                {
                    return true;
                }

                // Ignore windows with "" as title
                int windowTextLength = PInvoke.GetWindowTextLength(hWnd);
                if (windowTextLength == 0)
                {
                    return true;
                }

                // Ignore suspended Windows Store apps
                if (PInvoke.DwmGetWindowAttribute(hWnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, out BOOL cloaked).Failed)
                {
                    Logger.Log($"Cannot get property DWMWA_CLOAKED. This is normal on Windows 7.");
                }
                else if (cloaked)
                {
                    return true;
                }

                string name = PInvoke.GetWindowText(hWnd, windowTextLength + 1);
                if (PInvoke.GetWindowThreadProcessId(hWnd, out uint processId) == 0)
                {
                    // It has just been closed
                    return true;
                }
                string filename = GetProcessFilename(processId, name);

                windows.Add((hWnd, name, filename));
                return true;
            },
            IntPtr.Zero
        ).AssertSuccess("EnumWindows failed");

        return windows;
    }

    // Only used by FindWindows. A window always belongs to the same process
    private static readonly Dictionary<(HWND Window, uint Process), string> knownFiles = new();

    /// <summary>Visible windows of some programs. Much faster than GetAll, for searching repeatedly.</summary>
    public static IReadOnlyList<(HWND Window, string File)> FindWindows(IReadOnlyCollection<string> filenames)
    {
        List<(HWND, string)> result = new();
        lock (knownFiles)
        {
            HashSet<(HWND, uint)> existing = new();
            _ = PInvoke.EnumWindows(
                (hWnd, lParam) =>
                {
                    if (!PInvoke.IsWindowVisible(hWnd) || PInvoke.GetWindowTextLength(hWnd) == 0)
                    {
                        return true;
                    }
                    _ = PInvoke.GetWindowThreadProcessId(hWnd, out uint processId);
                    _ = existing.Add((hWnd, processId));
                    if (!knownFiles.TryGetValue((hWnd, processId), out string file))
                    {
                        file = GetProcessFilename(processId, "");
                        if (file.Length > 0)
                        {
                            knownFiles[(hWnd, processId)] = file;
                        }
                    }
                    bool cloaked = PInvoke.DwmGetWindowAttribute(hWnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, out BOOL value).Succeeded && value;
                    if (!cloaked && filenames.Contains(file, StringComparer.OrdinalIgnoreCase))
                    {
                        result.Add((hWnd, file));
                    }
                    return true;
                },
                IntPtr.Zero
            );
            foreach ((HWND, uint) closed in knownFiles.Keys.Where(k => !existing.Contains(k)).ToList())
            {
                _ = knownFiles.Remove(closed);
            }
        }
        return result;
    }

    public static string GetTitleFromHash(string hash)
    {
        string[] hashParts = hash.Split(new char[] { HASH_SEPARATOR }, 3);
        return hashParts.Length == 3 ? hashParts[2] : "";
    }

    public static string GetFilenameFromHash(string hash)
    {
        string[] hashParts = hash.Split(new char[] { HASH_SEPARATOR }, 3);
        return hashParts.Length == 3 ? hashParts[1] : "";
    }

    public static string HashFromFilename(string filename)
    {
        return $"{HASH_SEPARATOR}{filename}{HASH_SEPARATOR}";
    }

    public static string GetProcessFilename(uint processId, string backupName)
    {
        HANDLE processHandle = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        try
        {
            return PInvoke.QueryFullProcessImageName(processHandle, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, 512);
        }
        catch (ExternalException)
        {
            Logger.Log($"Failed to get filename for '{backupName}'. Process may be suspended.");
            return backupName;
        }
        finally
        {
            // This is done every few seconds, and the entire computer gets slower if they are never closed
            _ = PInvoke.CloseHandle(processHandle);
        }
    }
}
