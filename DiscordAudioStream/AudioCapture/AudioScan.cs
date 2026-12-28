using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// The audio devices, and the programs that have opened them. Windows keeps working for each object that is used here
/// until it is released. NAudio leaves that to the garbage collector, so it isn't suitable for something that is repeated
/// during the whole stream.
/// </summary>
internal sealed class AudioScan
{
    private const int VALID_MS = 1500;
    private const int RENDER = 0;
    private const int ROLE_MULTIMEDIA = 1;
    private const int DEVICE_STATE_ACTIVE = 1;
    private const int CLSCTX_ALL = 23;

    private static readonly object scanLock = new();
    private static readonly ConcurrentDictionary<string, string> names = new();
    private static readonly ConcurrentDictionary<string, bool> monitors = new();
    private static readonly Stopwatch age = new();
    private static AudioScan? latest;
    private static volatile bool failed;
    // It also fails if a device disappears at that moment, for example when a monitor is turned off
    private const int MAX_FAILURES = 3;
    private static int failures;

    /// <summary>Whether the slower method is being used.</summary>
    public static bool HasFailed => failed;

    /// <summary>Whether this device is a monitor or a TV. False if the devices have not been listed yet.</summary>
    public static bool IsMonitor(string deviceId)
    {
        return monitors.ContainsKey(deviceId);
    }

    public sealed record Session(uint ProcessId, string DeviceId, AudioSessionState State);

    public IReadOnlyList<(string Id, string Name)> Devices { get; private init; } = Array.Empty<(string, string)>();
    public string? DefaultDeviceId { get; private init; }
    public IReadOnlyList<Session> Sessions { get; private init; } = Array.Empty<Session>();

    /// <summary>Several questions that are made at the same time share the answer. Don't call it from the UI thread.</summary>
    public static AudioScan Recent()
    {
        lock (scanLock)
        {
            if (latest == null || age.ElapsedMilliseconds > VALID_MS)
            {
                latest = failed ? ScanWithNAudio() : TryScan();
                age.Restart();
            }
            return latest;
        }
    }

    private static AudioScan TryScan()
    {
        try
        {
            AudioScan result = Scan();
            failures = 0;
            return result;
        }
        catch (Exception e)
        {
            Logger.Log("Failed to list the programs that play audio, using the slower method:");
            Logger.Log(e);
            AudioScan result = ScanWithNAudio();
            // If both have failed, the problem is probably temporary
            failures++;
            failed = failures >= MAX_FAILURES;
            return result;
        }
    }

    private static AudioScan ScanWithNAudio()
    {
        List<(string, string)> devices = new();
        List<Session> sessions = new();
        using MMDeviceEnumerator deviceEnumerator = new();
        foreach (MMDevice device in deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                devices.Add((device.ID, device.FriendlyName));
                CheckMonitor(device);
                SessionCollection opened = device.AudioSessionManager.Sessions;
                for (int i = 0; i < opened.Count; i++)
                {
                    using AudioSessionControl session = opened[i];
                    sessions.Add(new(session.GetProcessID, device.ID, session.State));
                }
            }
        }
        using MMDevice? defaultDevice = deviceEnumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            ? deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : null;
        return new() { Devices = devices, DefaultDeviceId = defaultDevice?.ID, Sessions = sessions };
    }

    /// <summary>Must be called after moving a program to another device.</summary>
    public static void Forget()
    {
        lock (scanLock)
        {
            latest = null;
        }
    }

    private static AudioScan Scan()
    {
        List<string> devices = new();
        List<Session> sessions = new();
        string? defaultDevice = null;

        (IMMDeviceCollection collection, IMMDevice? device) = Enumerate();
        try
        {
            if (device != null)
            {
                defaultDevice = TakeId(device);
            }
            collection.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                collection.Item(i, out device);
                devices.Add(ReadDevice(device, sessions));
            }
        }
        finally
        {
            Release(collection);
        }

        if (devices.Any(id => !names.ContainsKey(id)))
        {
            ReadNames();
        }
        return new()
        {
            Devices = devices.Select(id => (id, names.TryGetValue(id, out string name) ? name : id)).ToList(),
            DefaultDeviceId = defaultDevice,
            Sessions = sessions,
        };
    }

    // Don't let .NET see the enumerator. If it already knows this object, NAudio fails to use it with its own class
    private static unsafe (IMMDeviceCollection Devices, IMMDevice? Default) Enumerate()
    {
        const int ENUM_AUDIO_ENDPOINTS = 3;
        const int GET_DEFAULT_AUDIO_ENDPOINT = 4;
        Guid classId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
        Guid interfaceId = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
        Marshal.ThrowExceptionForHR(CoCreateInstance(ref classId, IntPtr.Zero, CLSCTX_ALL, ref interfaceId, out IntPtr enumerator));
        try
        {
            IntPtr* methods = *(IntPtr**)enumerator;
            IntPtr devices;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr*, int>)methods[ENUM_AUDIO_ENDPOINTS])(
                enumerator, RENDER, DEVICE_STATE_ACTIVE, &devices));
            IntPtr defaultDevice = IntPtr.Zero;
            // It fails if there are no devices
            _ = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr*, int>)methods[GET_DEFAULT_AUDIO_ENDPOINT])(
                enumerator, RENDER, ROLE_MULTIMEDIA, &defaultDevice);
            return ((IMMDeviceCollection)TakeObject(devices)!, (IMMDevice?)TakeObject(defaultDevice));
        }
        finally
        {
            _ = Marshal.Release(enumerator);
        }
    }

    private static object? TakeObject(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
        {
            return null;
        }
        object result = Marshal.GetObjectForIUnknown(pointer);
        _ = Marshal.Release(pointer);
        return result;
    }

    private static string TakeId(IMMDevice device)
    {
        try
        {
            device.GetId(out string id);
            return id;
        }
        finally
        {
            Release(device);
        }
    }

    private static string ReadDevice(IMMDevice device, List<Session> sessions)
    {
        object? manager = null;
        IAudioSessionEnumerator? opened = null;
        try
        {
            device.GetId(out string deviceId);
            Guid managerId = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref managerId, CLSCTX_ALL, IntPtr.Zero, out manager);
            ((IAudioSessionManager2)manager).GetSessionEnumerator(out opened);
            opened.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                opened.GetSession(i, out object session);
                try
                {
                    IAudioSessionControl2 control = (IAudioSessionControl2)session;
                    control.GetState(out AudioSessionState state);
                    control.GetProcessId(out uint processId);
                    sessions.Add(new(processId, deviceId, state));
                }
                finally
                {
                    Release(session);
                }
            }
            return deviceId;
        }
        finally
        {
            Release(opened);
            Release(manager);
            Release(device);
        }
    }

    private static void ReadNames()
    {
        using MMDeviceEnumerator devices = new();
        foreach (MMDevice device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                names[device.ID] = device.FriendlyName;
                CheckMonitor(device);
            }
        }
    }

    private static void CheckMonitor(MMDevice device)
    {
        const uint DIGITAL_AUDIO_DISPLAY_DEVICE = 9;
        try
        {
            if (device.Properties.Contains(PropertyKeys.PKEY_AudioEndpoint_FormFactor)
                // It sends the audio to the device of the user
                && !device.FriendlyName.Contains("NVIDIA Broadcast")
                && Convert.ToUInt32(device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value, CultureInfo.InvariantCulture) == DIGITAL_AUDIO_DISPLAY_DEVICE)
            {
                monitors[device.ID] = true;
            }
        }
        catch (Exception e)
        {
            Logger.Log("Unknown type of audio device: " + e.Message);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject != null)
        {
            _ = Marshal.ReleaseComObject(comObject);
        }
    }

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoCreateInstance(
        ref Guid classId, IntPtr outer, int context, ref Guid interfaceId, out IntPtr created);

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid interfaceId, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
        void OpenPropertyStore(int access, out IntPtr store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr sessionId, uint flags, out IntPtr control);
        void GetSimpleAudioVolume(IntPtr sessionId, uint flags, out IntPtr volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState(out AudioSessionState state);
        void GetDisplayName(out IntPtr name);
        void SetDisplayName(IntPtr name, IntPtr context);
        void GetIconPath(out IntPtr path);
        void SetIconPath(IntPtr path, IntPtr context);
        void GetGroupingParam(out Guid group);
        void SetGroupingParam(ref Guid group, IntPtr context);
        void RegisterAudioSessionNotification(IntPtr events);
        void UnregisterAudioSessionNotification(IntPtr events);
        void GetSessionIdentifier(out IntPtr id);
        void GetSessionInstanceIdentifier(out IntPtr id);
        void GetProcessId(out uint processId);
    }
}
