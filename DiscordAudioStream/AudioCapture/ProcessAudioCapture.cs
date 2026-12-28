using System.Runtime.InteropServices;

using NAudio.Wave;

namespace DiscordAudioStream.AudioCapture;

/// <summary>
/// Captures the audio of a process and its child processes, without changing where they are played.
/// Requires Windows 10 2004 or newer.
/// https://learn.microsoft.com/windows/win32/api/audioclientactivationparams
/// </summary>
internal sealed class ProcessAudioCapture : IDisposable
{
    private const string PROCESS_LOOPBACK_DEVICE = @"VAD\Process_Loopback";
    private const int ACTIVATION_TIMEOUT_MS = 5000;
    private const int WAIT_FOR_DATA_MS = 100;
    private const long BUFFER_DURATION = 200 * 10_000;

    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 2;

    private readonly uint processId;
    private readonly ManualResetEvent stop = new(false);
    private readonly TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Thread? thread;

    public ProcessAudioCapture(uint processId)
    {
        this.processId = processId;
    }

    /// <summary>Called from a background thread. The number is the amount of valid bytes in the array.</summary>
    public event Action<byte[], int>? DataAvailable;

    public WaveFormat WaveFormat { get; } = new(48000, 16, 2);

    /// <summary>False if Windows has interrupted it, for example because the audio service was restarted.</summary>
    public bool IsWorking => thread?.IsAlive ?? false;

    /// <summary>Throws an exception if the audio can't be captured.</summary>
    public void Start()
    {
        thread = new(Run) { IsBackground = true, Name = "Process audio" };
        // The interfaces can only be used from the apartment that has created them
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        _ = started.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _ = stop.Set();
        // Don't dispose the event if the thread is still using it
        if (thread == null || thread.Join(1000))
        {
            stop.Dispose();
        }
    }

    private void Run()
    {
        ThreadLoads.Register("Audio capture");
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        try
        {
            using AutoResetEvent dataReady = new(false);
            client = Activate();
            Initialize(client);
            client.SetEventHandle(dataReady.SafeWaitHandle.DangerousGetHandle());
            Guid captureId = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref captureId, out object service);
            capture = (IAudioCaptureClient)service;
            client.Start();
            _ = started.TrySetResult(true);

            WaitHandle[] handles = { stop, dataReady };
            // There is no data while the process is silent, so timeouts are expected
            while (WaitHandle.WaitAny(handles, WAIT_FOR_DATA_MS) != 0)
            {
                ReadPackets(capture);
            }
            client.Stop();
        }
        catch (Exception e)
        {
            if (!started.TrySetException(e))
            {
                Logger.Log("Capture of the process audio has stopped:");
                Logger.Log(e);
            }
        }
        finally
        {
            Release(capture);
            Release(client);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject != null)
        {
            _ = Marshal.ReleaseComObject(comObject);
        }
    }

    private void ReadPackets(IAudioCaptureClient capture)
    {
        capture.GetNextPacketSize(out uint packetFrames);
        while (packetFrames > 0)
        {
            capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
            byte[] bytes = new byte[frames * WaveFormat.BlockAlign];
            if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) == 0)
            {
                Marshal.Copy(data, bytes, 0, bytes.Length);
            }
            capture.ReleaseBuffer(frames);
            DataAvailable?.Invoke(bytes, bytes.Length);
            capture.GetNextPacketSize(out packetFrames);
        }
    }

    private void Initialize(IAudioClient client)
    {
        IntPtr format = Marshal.AllocHGlobal(Marshal.SizeOf(WaveFormat));
        try
        {
            Marshal.StructureToPtr(WaveFormat, format, false);
            uint flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM;
            client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, BUFFER_DURATION, 0, format, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(format);
        }
    }

    private IAudioClient Activate()
    {
        ActivationParams activation = new() { Type = 1, ProcessId = processId, Mode = 0 };
        int size = Marshal.SizeOf(activation);
        IntPtr blob = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(activation, blob, false);
            BlobPropVariant variant = new() { Type = 65, Size = (uint)size, Data = blob };
            using ActivationHandler handler = new();
            Guid clientId = typeof(IAudioClient).GUID;
            ActivateAudioInterfaceAsync(PROCESS_LOOPBACK_DEVICE, ref clientId, ref variant, handler, out IActivateAudioInterfaceAsyncOperation operation);
            bool completed = handler.Wait(ACTIVATION_TIMEOUT_MS);
            if (!completed)
            {
                throw new TimeoutException("The audio of the process could not be activated");
            }
            operation.GetActivateResult(out int result, out object? client);
            Marshal.ThrowExceptionForHR(result);
            return (IAudioClient)client!;
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        ref Guid riid,
        ref BlobPropVariant activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams
    {
        public int Type;
        public uint ProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobPropVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public uint Size;
        public IntPtr Data;
    }

    // The callback comes from another thread, IAgileObject is required
    [ComVisible(true)]
    private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject, IDisposable
    {
        private readonly ManualResetEventSlim completed = new();

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            completed.Set();
        }

        public bool Wait(int timeoutMs)
        {
            return completed.Wait(timeoutMs);
        }

        public void Dispose()
        {
            completed.Dispose();
        }
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject
    {
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object? activatedInterface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr audioSessionGuid);
        void GetBufferSize(out uint bufferFrames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint paddingFrames);
        void IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr eventHandle);
        void GetService(ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
