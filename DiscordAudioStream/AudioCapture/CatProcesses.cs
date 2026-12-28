using System.Runtime.InteropServices;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Finds the processes of the cat, or of the selected mascot. The audio of the usual mascot is played by WebView2, which is not always started by itself,
/// but its windows are always inside of the window of the cat.
/// </summary>
internal static class CatProcesses
{
    /// <summary>The audio of these processes and all their descendants belongs to the cat.</summary>
    public static List<uint> FindRoots()
    {
        HashSet<uint> cat = Companion.FindProcesses();
        if (cat.Count == 0)
        {
            return new();
        }
        HashSet<uint> all = new(cat);
        all.UnionWith(FindOwnersOfInnerWindows(cat));
        return ProcessTree.RemoveDescendants(all);
    }

    private static HashSet<uint> FindOwnersOfInnerWindows(HashSet<uint> processes)
    {
        HashSet<uint> owners = new();
        EnumCallback onInnerWindow = (window, parameter) =>
        {
            _ = GetWindowThreadProcessId(window, out uint owner);
            _ = owners.Add(owner);
            return true;
        };
        EnumCallback onWindow = (window, parameter) =>
        {
            _ = GetWindowThreadProcessId(window, out uint owner);
            if (processes.Contains(owner))
            {
                _ = EnumChildWindows(window, onInnerWindow, IntPtr.Zero);
            }
            return true;
        };
        _ = EnumWindows(onWindow, IntPtr.Zero);
        GC.KeepAlive(onInnerWindow);
        _ = owners.Remove(0);
        return owners;
    }

    private delegate bool EnumCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumWindows(EnumCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumChildWindows(IntPtr window, EnumCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
