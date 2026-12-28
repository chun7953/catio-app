using System.Diagnostics;

using NAudio.CoreAudioApi.Interfaces;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// The usual mascot plays its audio with WebView2, which is also used by other programs. Windows remembers the output device of
/// a program by the path of its file, so moving the audio of the cat may also move the audio of those programs.
/// </summary>
internal static class WebViews
{
    private const string NAME = "msedgewebview2";

    // It starts programs for others, so it doesn't tell who is using them
    private const string SERVICE_HOST = "svchost";

    /// <summary>The ones that may belong to the cat and have opened this device.</summary>
    public static List<uint> FindWithoutOwner(string? deviceId)
    {
        return !MayBeUsedByCat() ? new() : FindOnDevice(deviceId, onlyActive: false).Where(id => FindOwner(id) == null).ToList();
    }

    /// <summary>The usual mascot always uses it, but most of the other mascots don't.</summary>
    public static bool MayBeUsedByCat()
    {
        return !Edition.IsGeneral || ProcessTree.AddDescendants(CatProcesses.FindRoots()).Overlaps(ProcessTree.FindByName(NAME));
    }

    // Whether the mascot was using it when its audio was moved, even if the mascot has been closed since then
    private static volatile bool silenced;

    /// <summary>Must be called when the audio of the mascot is moved to another device.</summary>
    public static void RememberSilenced()
    {
        silenced = silenced || MayBeUsedByCat();
    }

    /// <summary>Whether the audio of other programs that use it may have been moved together with the one of the mascot.</summary>
    public static bool MayBeSilenced()
    {
        return silenced || MayBeUsedByCat();
    }

    /// <summary>All of them, even if they belong to another program.</summary>
    public static List<uint> FindOnDevice(string? deviceId, bool onlyActive)
    {
        HashSet<uint> all = ProcessTree.FindByName(NAME);
        if (deviceId == null || all.Count == 0)
        {
            return new();
        }
        return AudioScan.Recent().Sessions
            .Where(s => s.DeviceId == deviceId && all.Contains(s.ProcessId))
            .Where(s => onlyActive
                ? s.State == AudioSessionState.AudioSessionStateActive
                : s.State != AudioSessionState.AudioSessionStateExpired)
            .Select(s => s.ProcessId)
            .Distinct()
            .ToList();
    }

    /// <summary>Another program that is playing on the device of the cat, so the user can't hear it. Null if there is none.</summary>
    public static string? FindSilencedProgram(string? catDeviceId)
    {
        return !MayBeSilenced() ? null : FindOnDevice(catDeviceId, onlyActive: true).Select(FindOwner).FirstOrDefault(owner => owner != null);
    }

    // Null if it belongs to the cat, or if it's not known
    private static string? FindOwner(uint processId)
    {
        return FindOwner(ProcessTree.GetAncestors(processId).Select(GetName));
    }

    /// <param name="ancestors">Names of the programs, from the parent to the oldest one.</param>
    internal static string? FindOwner(IEnumerable<string?> ancestors)
    {
        string? owner = ancestors.FirstOrDefault(name => !IsName(name, NAME));
        return IsName(owner, Companion.ProcessName) || IsName(owner, SERVICE_HOST) ? null : owner;
    }

    private static bool IsName(string? name, string expected)
    {
        return string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetName(uint processId)
    {
        try
        {
            using Process process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // It has just been closed
            return null;
        }
    }
}
