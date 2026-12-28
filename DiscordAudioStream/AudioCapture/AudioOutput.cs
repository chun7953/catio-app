using NAudio.Wave;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Selects the device where the audio of the stream is played. Discord captures the audio of this program,
/// so it should be a device that nobody listens to. Otherwise, the user hears everything that is streamed.
/// </summary>
internal static class AudioOutput
{
    /// <summary>Use an unused device if there is one, or else the default device.</summary>
    public const string AUTOMATIC = "";

    // The cat is played on the same device. VB-CABLE also has "CABLE In 16ch", but only one of the two can be open:
    // if this program used it, Windows would move the cat to the headphones of the user
    private const string CABLE_NAME = "CABLE Input";

    // The other end of the same cable, see above
    private const string UNUSABLE_CABLE_NAME = "CABLE In 16ch";

    public enum AudioProblem
    {
        None,
        /// <summary>There is no device for the audio of the stream, so the viewers hear nothing.</summary>
        NoDevice,
        /// <summary>The user listens to the selected device, and hears the audio of the stream.</summary>
        Audible,
        /// <summary>There is no device where the cat can be moved to.</summary>
        CatAudible,
        /// <summary>Windows plays everything on the virtual cable, so the user hears nothing.</summary>
        EverythingSilenced,
    }

    /// <summary>Result of the last check.</summary>
    public static AudioProblem Problem { get; private set; }

    /// <summary>Whether VB-CABLE was installed in the last check.</summary>
    public static bool HasCable { get; private set; }

    /// <summary>Program that the user can't hear because of the cat, see <see cref="WebViews"/>. Null if there is none.</summary>
    public static string? SilencedProgram { get; private set; }

    /// <summary>Find out if the selected device can't do what the user wants. Don't call it from the UI thread.</summary>
    public static void CheckProblem()
    {
        try
        {
            AudioScan scan = AudioScan.Recent();
            HasCable = FindByName(scan.Devices, CABLE_NAME) != null;
            AudioProblem problem = FindProblem(scan, FindDevice());
            if (problem != Problem)
            {
                Logger.Log($"Audio problem: {problem}, virtual cable: {HasCable}");
            }
            Problem = problem;
            SilencedProgram = Properties.Settings.Default.SilenceCat ? WebViews.FindSilencedProgram(FindCatDevice()) : null;
        }
        catch (Exception e)
        {
            Logger.Log("Failed to check the audio output, trying again later:");
            Logger.Log(e);
        }
    }

    private static AudioProblem FindProblem(AudioScan scan, string? outputId)
    {
        // The installer of VB-CABLE may do this. If Catio doesn't need that device, the user may want it
        bool isCableDefault = scan.Devices.Any(d => d.Id == scan.DefaultDeviceId && AppAudio.IsVirtualCable(d.Name));
        AudioProblem catAudible = isCableDefault ? AudioProblem.EverythingSilenced : AudioProblem.CatAudible;
        if (!Properties.Settings.Default.StreamGameAudio && !Properties.Settings.Default.StreamCatAudio)
        {
            // The user wants a silent stream, but the cat may still have to be moved to another device
            bool audible = FindCatDevice() == null || (SilentMonitor.IsSelection(SelectedId) && SilentMonitor.HasFailed);
            return Properties.Settings.Default.SilenceCat && audible ? catAudible : AudioProblem.None;
        }
        if (outputId == null)
        {
            return AudioProblem.NoDevice;
        }
        if (SilentMonitor.IsSelection(SelectedId))
        {
            return SilentMonitor.HasFailed ? AudioProblem.Audible : AudioProblem.None;
        }
        if (isCableDefault && outputId == scan.DefaultDeviceId)
        {
            return AudioProblem.EverythingSilenced;
        }
        if (AppAudio.IsVirtualCable(scan.Devices.First(d => d.Id == outputId).Name))
        {
            return AudioProblem.None;
        }
        if (outputId == scan.DefaultDeviceId || IsUsedByOthers(scan, outputId))
        {
            return AudioProblem.Audible;
        }
        return Properties.Settings.Default.SilenceCat && FindCatDevice() == null ? catAudible : AudioProblem.None;
    }

    // If the game or another program is playing there, the user is probably listening
    private static bool IsUsedByOthers(AudioScan scan, string deviceId)
    {
        using System.Diagnostics.Process current = System.Diagnostics.Process.GetCurrentProcess();
        HashSet<uint> ignored = ProcessTree.AddDescendants(CatProcesses.FindRoots());
        _ = ignored.Add((uint)current.Id);
        _ = ignored.Add(0);
        return scan.Sessions.Any(s => s.DeviceId == deviceId
            && s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive
            && !ignored.Contains(s.ProcessId));
    }

    /// <summary>VB-CABLE isn't included, the user has to install it.</summary>
    public static void OpenCablePage()
    {
        WebPage.Open("https://vb-audio.com/Cable/");
    }

    /// <summary>The device that is used automatically, it doesn't need to be selected.</summary>
    public static bool IsAutomaticDevice(string name)
    {
        return name.StartsWith(CABLE_NAME, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUnusable(string name)
    {
        return name.StartsWith(UNUSABLE_CABLE_NAME, StringComparison.OrdinalIgnoreCase);
    }

    public static string SelectedId
    {
        get => Properties.Settings.Default.AudioOutputID;
        set
        {
            Properties.Settings.Default.AudioOutputID = value;
            Logger.Log("Audio output: " + (value.Length == 0 ? "automatic" : value));
        }
    }

    public static IReadOnlyList<(string Id, string Name)> GetDevices()
    {
        return AudioScan.Recent().Devices;
    }

    /// <summary>Device where the user doesn't hear the cat. Null if there is none.</summary>
    public static string? FindCatDevice()
    {
        AudioScan scan = AudioScan.Recent();
        if (SilentMonitor.IsSelection(SelectedId))
        {
            return SilentMonitor.Resolve(SelectedId, scan);
        }
        // Another virtual cable that is only used by this program
        string? id = scan.Devices.Any(d => d.Id == SelectedId && AppAudio.IsVirtualCable(d.Name))
            ? SelectedId
            : FindByName(scan.Devices, CABLE_NAME);
        return id == scan.DefaultDeviceId ? null : id;
    }

    private static string? FindByName(IEnumerable<(string Id, string Name)> devices, string name)
    {
        return devices.FirstOrDefault(d => d.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).Id;
    }

    /// <summary>Returns null if the default device must be used.</summary>
    public static string? FindDevice()
    {
        try
        {
            if (SilentMonitor.IsSelection(SelectedId))
            {
                // Don't use the virtual cable if the monitor is not available, the user doesn't want to use it
                return SilentMonitor.Resolve(SelectedId, AudioScan.Recent());
            }
            IReadOnlyList<(string Id, string Name)> devices = GetDevices();
            return devices.Any(d => d.Id == SelectedId) ? SelectedId : FindByName(devices, CABLE_NAME);
        }
        catch (Exception e)
        {
            Logger.Log("Failed to select an audio output, using the default device:");
            Logger.Log(e);
            return null;
        }
    }

    /// <param name="id">Result of FindDevice. It isn't called again, because the device may have been disconnected since then.</param>
    public static IWavePlayer Create(string? id)
    {
        Logger.Log("Playing the audio of the stream on: " + (id ?? "default device"));
        return new SharedModeOutput(id);
    }
}
