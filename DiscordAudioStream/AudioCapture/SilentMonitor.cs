using NAudio.CoreAudioApi;

using DiscordAudioStream.Properties;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Uses the audio output of a monitor instead of a virtual cable. Windows mutes it after mixing the programs, so what they
/// play can still be captured, but it can't be heard. It is only muted while it is selected in the menu.
/// </summary>
internal static class SilentMonitor
{
    private const string PREFIX = "silent:";
    private const char SEPARATOR = ';';

    private static readonly object muteLock = new();
    private const int RELEASE_TIMEOUT_MS = 1000;
    // Devices that have been muted by this program, also by a previous run that was closed unexpectedly
    private static readonly HashSet<string> muted =
        new(Settings.Default.MutedMonitors.Split(new[] { SEPARATOR }, StringSplitOptions.RemoveEmptyEntries));

    private static volatile bool closing;

    /// <summary>True if Windows didn't allow muting the selected monitor, so the user may hear it.</summary>
    public static bool HasFailed { get; private set; }

    /// <summary>Value of the audio output setting that selects this device.</summary>
    public static string GetSelection(string deviceId)
    {
        return PREFIX + deviceId;
    }

    public static bool IsSelection(string selectedId)
    {
        return selectedId.StartsWith(PREFIX, StringComparison.Ordinal);
    }

    /// <summary>Null if the monitor is disconnected, or if the user is listening to it.</summary>
    public static string? Resolve(string selectedId, AudioScan scan)
    {
        string id = selectedId.Substring(PREFIX.Length);
        return id != scan.DefaultDeviceId && scan.Devices.Any(d => d.Id == id) ? id : null;
    }

    /// <summary>Mutes the selected monitor, and restores the other ones. Must be called regularly from a background thread.</summary>
    public static void Update()
    {
        lock (muteLock)
        {
            if (closing)
            {
                // It was waiting for Release, which has restored everything
                return;
            }
            string selected = AudioOutput.SelectedId;
            if (muted.Count == 0 && !IsSelection(selected))
            {
                return;
            }
            string? wanted = IsSelection(selected) ? Resolve(selected, AudioScan.Recent()) : null;
            bool changed = Restore(except: wanted);
            // Also if it was muted before, because it may have been unmuted outside of Catio
            if (wanted != null && SetMute(wanted, true))
            {
                changed |= muted.Add(wanted);
            }
            if (changed)
            {
                string value = GetSetting();
                InvokeOnUI.RunAsync(() => Settings.Default.MutedMonitors = value);
            }
        }
    }

    /// <summary>Must be called from the UI thread before closing the program.</summary>
    public static void Release()
    {
        closing = true;
        if (!Monitor.TryEnter(muteLock, RELEASE_TIMEOUT_MS))
        {
            // It is restored the next time that the program is opened
            Logger.Log("Windows is not answering, the monitors were not restored");
            return;
        }
        try
        {
            if (Restore(except: null))
            {
                Settings.Default.MutedMonitors = GetSetting();
            }
        }
        finally
        {
            Monitor.Exit(muteLock);
        }
    }

    private static string GetSetting()
    {
        return string.Join(SEPARATOR.ToString(), muted);
    }

    // The ones that are disconnected can't be changed, try again when they are available
    private static bool Restore(string? except)
    {
        List<string> restored = muted.Where(id => id != except && SetMute(id, false)).ToList();
        muted.ExceptWith(restored);
        return restored.Count > 0;
    }

    /// <returns>False if nothing was changed.</returns>
    private static bool SetMute(string deviceId, bool mute)
    {
        try
        {
            using MMDeviceEnumerator enumerator = new();
            using MMDevice device = enumerator.GetDevice(deviceId);
            if (mute && device.AudioEndpointVolume.Mute)
            {
                // Nothing to do. If it was muted by the user, it isn't restored later
                HasFailed = false;
                return false;
            }
            device.AudioEndpointVolume.Mute = mute;
            HasFailed = false;
            Logger.Log($"{device.FriendlyName}: mute = {mute}");
            return true;
        }
        catch (Exception e)
        {
            HasFailed |= mute;
            Logger.Log($"Failed to change the mute state of {deviceId}: {e.Message}");
            return false;
        }
    }
}
