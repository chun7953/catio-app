using System.Diagnostics;
using System.Runtime.InteropServices;

using NAudio.CoreAudioApi.Interfaces;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Keeps the audio of the usual mascot on the captured device, so that the user doesn't hear it. This is the same
/// setting as in the volume mixer of Windows, which is lost sometimes. Only the processes of the cat are changed.
/// </summary>
internal static class CatAudioRouter
{
    // The processes that will play on this device, even if they were silent when it was changed
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, bool> prepared = new();
    private static string? preparedDevice;

    private static readonly object routeLock = new();
    private static bool closing;

    /// <summary>Returns true if the audio was being played on another device.</summary>
    public static bool Route(string deviceId)
    {
        lock (routeLock)
        {
            return !closing && RouteProcesses(CatProcesses.FindRoots(), deviceId);
        }
    }

    /// <summary>Let the cat play on the default device.</summary>
    public static void Reset()
    {
        lock (routeLock)
        {
            prepared.Clear();
            RestoreAll();
            AudioScan.Forget();
        }
    }

    /// <summary>
    /// Undoes everything before exiting. Otherwise, the user could never hear the cat again, or other programs that use
    /// WebView2. Windows only allows it while one of them is running.
    /// </summary>
    public static void Release()
    {
        lock (routeLock)
        {
            closing = true;
            RestoreAll();
        }
    }

    // The mascot may have been closed before, but the other programs that use the same WebView2 are still silent
    private static void RestoreAll()
    {
        IEnumerable<uint> cat = FindSessions(CatProcesses.FindRoots(), onlyActive: false).Select(s => s.ProcessId);
        List<uint> others = WebViews.MayBeSilenced() ? WebViews.FindOnDevice(preparedDevice ?? AudioOutput.FindCatDevice(), onlyActive: false) : new();
        foreach (uint processId in cat.Concat(others).Distinct().ToList())
        {
            try
            {
                AudioPolicy.SetOutputDevice(processId, null);
                Logger.Log($"Process {processId} will play on the default device again");
            }
            catch (Exception e)
            {
                // It may have been closed, continue with the others
                Logger.Log(e);
            }
        }
    }

    public static bool RouteProcesses(IEnumerable<uint> roots, string deviceId)
    {
        if (preparedDevice != deviceId)
        {
            prepared.Clear();
            preparedDevice = deviceId;
        }
        List<uint> rootList = roots.ToList();
        WebViews.RememberSilenced();
        List<(uint ProcessId, string DeviceId)> active = FindSessions(rootList);
        List<uint> misplaced = active.Where(s => s.DeviceId != deviceId).Select(s => s.ProcessId).Distinct().ToList();
        active.ForEach(s => prepared[s.ProcessId] = true);
        // Don't wait until the user hears the first click
        foreach (uint processId in FindSessions(rootList, onlyActive: false).Select(s => s.ProcessId).Distinct().Where(id => prepared.TryAdd(id, true)).ToList())
        {
            Logger.Log($"Process {processId} of the cat will play on {deviceId}");
            try
            {
                AudioPolicy.SetOutputDevice(processId, null);
                AudioPolicy.SetOutputDevice(processId, deviceId);
            }
            catch (Exception e)
            {
                // If it is still running, it will be moved when it plays something
                Logger.Log(e);
            }
        }
        foreach (uint processId in misplaced)
        {
            Logger.Log($"Process {processId} of the cat is playing on another device, moving it to {deviceId}");
            // The setting may already have this value although the audio is somewhere else, so it must be changed twice
            AudioPolicy.SetOutputDevice(processId, null);
            AudioPolicy.SetOutputDevice(processId, deviceId);
        }
        if (misplaced.Count > 0)
        {
            AudioScan.Forget();
        }
        return misplaced.Count > 0;
    }

    /// <summary>
    /// The processes that really play the audio of the cat. If there are none yet, returns the ones that will start them.
    /// </summary>
    public static List<uint> FindAudioProcesses()
    {
        List<uint> roots = CatProcesses.FindRoots();
        if (roots.Count == 0)
        {
            return roots;
        }
        List<uint> playing = FindSessions(roots, onlyActive: false).Select(s => s.ProcessId).Distinct().ToList();
        if (playing.Count > 0)
        {
            return playing;
        }
        // It isn't always possible to know who has started WebView2. Never capture the ones of other programs
        List<uint> webViews = WebViews.FindWithoutOwner(AudioOutput.FindCatDevice());
        return webViews.Count > 0 ? webViews : roots;
    }

    private static List<(uint ProcessId, string DeviceId)> FindSessions(IEnumerable<uint> roots, bool onlyActive = true)
    {
        List<(uint, string)> result = new();
        HashSet<uint> family = ProcessTree.AddDescendants(roots);
        if (family.Count == 0)
        {
            return result;
        }
        foreach (AudioScan.Session session in AudioScan.Recent().Sessions)
        {
            // An inactive session remains on the previous device after moving it
            bool usable = onlyActive
                ? session.State == AudioSessionState.AudioSessionStateActive
                : session.State != AudioSessionState.AudioSessionStateExpired;
            if (usable && family.Contains(session.ProcessId))
            {
                result.Add((session.ProcessId, session.DeviceId));
            }
        }
        return result;
    }
}

internal static class ProcessTree
{
    private const uint TH32CS_SNAPPROCESS = 2;

    public static List<uint> RemoveDescendants(HashSet<uint> processes)
    {
        if (processes.Count <= 1)
        {
            return processes.ToList();
        }
        Dictionary<uint, uint> parents = GetParents();
        return processes.Where(id => !GetAncestors(id, parents).Any(processes.Contains)).ToList();
    }

    /// <summary>From the parent to the oldest one that is still running.</summary>
    public static List<uint> GetAncestors(uint processId)
    {
        return GetAncestors(processId, GetParents());
    }

    private static Dictionary<uint, uint> GetParents()
    {
        return GetAll().ToDictionary(p => p.Id, p => p.Parent);
    }

    private static List<uint> GetAncestors(uint processId, Dictionary<uint, uint> parents)
    {
        List<uint> result = new();
        while (parents.TryGetValue(processId, out uint parent) && parents.ContainsKey(parent) && parent != 0 && !result.Contains(parent) && IsOlder(parent, processId))
        {
            result.Add(parent);
            processId = parent;
        }
        return result;
    }

    /// <summary>Returns these processes and everything that they have started.</summary>
    public static HashSet<uint> AddDescendants(IEnumerable<uint> processes)
    {
        HashSet<uint> result = new(processes);
        if (result.Count == 0)
        {
            return result;
        }

        List<(uint Id, uint Parent)> all = GetAll();
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach ((uint id, uint parent) in all)
            {
                changed |= result.Contains(parent) && !result.Contains(id) && IsOlder(parent, id) && result.Add(id);
            }
        }
        return result;
    }

    // Windows gives the numbers of the closed programs to new ones, and a program keeps the number of its parent forever. So a
    // program that is older than its supposed parent was started by another one, which doesn't exist anymore
    private static bool IsOlder(uint parent, uint child)
    {
        return GetStartTime(parent) is not long parentTime || GetStartTime(child) is not long childTime || parentTime <= childTime;
    }

    // Null if Windows doesn't allow reading it
    private static long? GetStartTime(uint processId)
    {
        const uint QUERY_LIMITED_INFORMATION = 0x1000;
        IntPtr process = OpenProcess(QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return GetProcessTimes(process, out long start, out _, out _, out _) ? start : null;
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    public static HashSet<uint> FindByName(string processName)
    {
        HashSet<uint> result = new();
        foreach (Process process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                _ = result.Add((uint)process.Id);
            }
        }
        return result;
    }

    private static List<(uint Id, uint Parent)> GetAll()
    {
        List<(uint, uint)> result = new();
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == new IntPtr(-1))
        {
            return result;
        }
        try
        {
            ProcessEntry entry = new() { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
            for (bool found = Process32FirstW(snapshot, ref entry); found; found = Process32NextW(snapshot, ref entry))
            {
                result.Add((entry.ProcessId, entry.ParentProcessId));
            }
        }
        finally
        {
            _ = CloseHandle(snapshot);
        }
        return result;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetProcessTimes(IntPtr process, out long start, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CloseHandle(IntPtr handle);
}

/// <summary>
/// Sets the output device of a program, like the volume mixer. Windows has no documented API for this,
/// other programs (such as EarTrumpet) use the same interface.
/// </summary>
internal static class AudioPolicy
{
    private const string CLASS_NAME = "Windows.Media.Internal.AudioPolicyConfig";
    private const string DEVICE_PREFIX = @"\\?\SWD#MMDEVAPI#";
    private const string RENDER_SUFFIX = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private const int RENDER = 0;
    private const int ROLE_CONSOLE = 0;
    private const int ROLE_MULTIMEDIA = 1;

    /// <summary>Pass null to use the default device.</summary>
    public static void SetOutputDevice(uint processId, string? deviceId)
    {
        string path = deviceId == null ? "" : DEVICE_PREFIX + deviceId + RENDER_SUFFIX;
        object factory = GetFactory();
        try
        {
            foreach (int role in new[] { ROLE_CONSOLE, ROLE_MULTIMEDIA })
            {
                int result = factory is IAudioPolicyConfigFactory current
                    ? current.SetPersistedDefaultAudioEndpoint(processId, RENDER, role, path)
                    : ((IAudioPolicyConfigFactoryOld)factory).SetPersistedDefaultAudioEndpoint(processId, RENDER, role, path);
                Marshal.ThrowExceptionForHR(result);
            }
        }
        finally
        {
            _ = Marshal.ReleaseComObject(factory);
        }
    }

    private static object GetFactory()
    {
        // The interface has another ID since Windows 11
        Guid id = typeof(IAudioPolicyConfigFactory).GUID;
        if (RoGetActivationFactory(CLASS_NAME, ref id, out object? factory) != 0 || factory == null)
        {
            id = typeof(IAudioPolicyConfigFactoryOld).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(CLASS_NAME, ref id, out factory));
        }
        return factory!;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA2101:Specify marshaling for P/Invoke string arguments", Justification = "HString is always Unicode")]
    [DllImport("combase.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int RoGetActivationFactory(
        [MarshalAs(UnmanagedType.HString)] string classId, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object? factory);

    [ComImport, Guid("AB3D4648-E242-459F-B02F-541C70306324"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IAudioPolicyConfigFactory
    {
        void Unused1();
        void Unused2();
        void Unused3();
        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();
        void Unused8();
        void Unused9();
        void Unused10();
        void Unused11();
        void Unused12();
        void Unused13();
        void Unused14();
        void Unused15();
        void Unused16();
        void Unused17();
        void Unused18();
        void Unused19();
        [PreserveSig]
        int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, [MarshalAs(UnmanagedType.HString)] string deviceId);
    }

    [ComImport, Guid("2A59116D-6C4F-45E0-A74F-707E3FEF9258"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IAudioPolicyConfigFactoryOld
    {
        void Unused1();
        void Unused2();
        void Unused3();
        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();
        void Unused8();
        void Unused9();
        void Unused10();
        void Unused11();
        void Unused12();
        void Unused13();
        void Unused14();
        void Unused15();
        void Unused16();
        void Unused17();
        void Unused18();
        void Unused19();
        [PreserveSig]
        int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, [MarshalAs(UnmanagedType.HString)] string deviceId);
    }
}
