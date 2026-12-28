using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;

namespace DiscordAudioStream;

/// <summary>
/// After an update, the old version keeps running in the background until the new one says that it works.
/// If that never happens, the old version is restored.
/// </summary>
internal static class UpdateGuard
{
    private const string EVENT_NAME = BuildInfo.INTERNAL_NAME + "_update_works";
    private const int TIMEOUT_MS = 60_000;
    private const int CHECK_INTERVAL_MS = 500;

    /// <summary>Must be called from the old version, after closing its windows and allowing another instance to run.</summary>
    public static void StartNewVersion(string arguments)
    {
        using EventWaitHandle works = new(false, EventResetMode.ManualReset, EVENT_NAME);
        string? error = TryNewVersion(arguments, works);
        if (error == null)
        {
            Logger.Log("The new version works");
            return;
        }

        Logger.Log("The new version doesn't work, returning to the old one: " + error);
        Updater.RestoreOldFiles(Application.ExecutablePath);
        // The old version remembers this number, to avoid installing it again
        Start($"--update-failed={Updater.AppliedBuild} --tray").Dispose();
    }

    /// <summary>Must be called from the new version when everything has been initialized.</summary>
    public static void ReportThatItWorks()
    {
        if (EventWaitHandle.TryOpenExisting(EVENT_NAME, out EventWaitHandle works))
        {
            using (works)
            {
                _ = works.Set();
            }
        }
    }

    /// <summary>The old version is still waiting. Don't display errors, exiting is enough to return to it.</summary>
    public static bool IsBeingTested()
    {
        if (!EventWaitHandle.TryOpenExisting(EVENT_NAME, out EventWaitHandle works))
        {
            return false;
        }
        using (works)
        {
            return !works.WaitOne(0);
        }
    }

    private static string? TryNewVersion(string arguments, EventWaitHandle works)
    {
        try
        {
            using Process process = Start(arguments);
            Stopwatch time = Stopwatch.StartNew();
            while (time.ElapsedMilliseconds < TIMEOUT_MS)
            {
                if (works.WaitOne(CHECK_INTERVAL_MS))
                {
                    return null;
                }
                if (process.HasExited)
                {
                    // The user can also close it immediately
                    return process.ExitCode == 0 ? null : "exit code " + process.ExitCode;
                }
            }
            process.Kill();
            process.WaitForExit();
            return "no answer";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return e.Message;
        }
    }

    private static Process Start(string arguments)
    {
        return Process.Start(new ProcessStartInfo(Application.ExecutablePath, arguments) { UseShellExecute = false });
    }
}
