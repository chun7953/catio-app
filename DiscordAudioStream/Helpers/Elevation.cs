using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DiscordAudioStream;

/// <summary>
/// Windows doesn't tell a normal program about the clicks on the window of a program that runs as administrator.
/// The usual mascot doesn't react to them in that case.
/// </summary>
internal static class Elevation
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_QUERY = 8;
    private const int TOKEN_ELEVATION = 20;
    private const int ERROR_ACCESS_DENIED = 5;

    /// <summary>Whether it runs as administrator. Null if it is unknown.</summary>
    public static bool? IsElevated(uint processId)
    {
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(process, TOKEN_QUERY, out token))
            {
                int error = Marshal.GetLastWin32Error();
                Logger.Log($"Can't read the permissions of process {processId}: {new Win32Exception(error).Message}");
                // A normal program can't read the ones of an administrator
                return error == ERROR_ACCESS_DENIED ? true : null;
            }
            return GetTokenInformation(token, TOKEN_ELEVATION, out int elevated, sizeof(int), out _) ? elevated != 0 : null;
        }
        finally
        {
            if (token != IntPtr.Zero)
            {
                _ = CloseHandle(token);
            }
            _ = CloseHandle(process);
        }
    }

    /// <summary>
    /// True if a program doesn't receive the clicks on the window of the other one. A program may have several processes, and
    /// it is unknown which one waits for the clicks, so one that runs as administrator is enough.
    /// </summary>
    public static bool MissesClicks(IReadOnlyCollection<uint> processes, uint otherProcess)
    {
        return processes.Count > 0 && IsElevated(otherProcess) == true && processes.All(id => IsElevated(id) == false);
    }

    public static string Describe(uint processId)
    {
        return IsElevated(processId) switch
        {
            true => Language.Pick("administrator", "管理者"),
            false => Language.Pick("normal", "普通"),
            null => Language.Pick("unknown", "不明"),
        };
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetTokenInformation(IntPtr token, int type, out int value, int size, out int returnedSize);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CloseHandle(IntPtr handle);
}
