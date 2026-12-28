namespace DiscordAudioStream;

/// <summary>
/// Only one Catio can be running. If it's opened again, the first one displays its window.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    // When the program restarts itself, the old process needs some time to exit
    private const int WAIT_FOR_EXIT_MS = 1500;

    private readonly Mutex? mutex;
    private readonly EventWaitHandle? openRequest;

    public bool IsFirst { get; private set; }

    /// <summary>The other one is running as administrator, so it can't be asked to do anything.</summary>
    public bool IsOtherElevated { get; private set; }

    public SingleInstance()
    {
        try
        {
            mutex = new(false, BuildInfo.INTERNAL_NAME + "_instance");
            openRequest = new(false, EventResetMode.AutoReset, BuildInfo.INTERNAL_NAME + "_open");
        }
        catch (UnauthorizedAccessException)
        {
            IsOtherElevated = true;
            return;
        }
        try
        {
            IsFirst = mutex.WaitOne(WAIT_FOR_EXIT_MS);
        }
        catch (AbandonedMutexException)
        {
            // The other process crashed, now this one owns the mutex
            IsFirst = true;
        }
    }

    /// <summary>
    /// Whether the edition for the usual mascot is running. Both would use the same audio device, and the name of their windows is
    /// the same.
    /// </summary>
    public static bool IsOtherEditionRunning()
    {
        if (!Edition.IsGeneral)
        {
            return false;
        }
        try
        {
            bool running = Mutex.TryOpenExisting(BuildInfo.APP_NAME + "_instance", out Mutex other);
            other?.Dispose();
            return running;
        }
        catch (UnauthorizedAccessException)
        {
            // It is running as administrator
            return true;
        }
    }

    public void RequestOpen()
    {
        _ = openRequest?.Set();
    }

    public void OnOpenRequested(Action action)
    {
        if (openRequest != null)
        {
            _ = ThreadPool.RegisterWaitForSingleObject(openRequest, (state, timedOut) => action(), null, Timeout.Infinite, executeOnlyOnce: false);
        }
    }

    /// <summary>Allows another process to replace this one. Must be called from the main thread.</summary>
    public void Release()
    {
        if (IsFirst)
        {
            IsFirst = false;
            mutex?.ReleaseMutex();
        }
    }

    public void Dispose()
    {
        Release();
        mutex?.Dispose();
        openRequest?.Dispose();
    }
}
