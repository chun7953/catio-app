using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DiscordAudioStream.VideoCapture;

/// <summary>Measures how regularly the frames are displayed.</summary>
internal static class FrameStats
{
    private const int LOG_INTERVAL_MS = 10_000;

    private static readonly object statsLock = new();
    private static readonly Stopwatch period = new();
    private static readonly Stopwatch sinceLastFrame = new();
    private static int frames;
    private static double longestGap;
    private static readonly List<double> delays = new();
    private static TimeSpan processorTime;
    private static bool displayedDirectly;
    private static string? lastResult;

    public static string LastResult
    {
        get
        {
            lock (statsLock)
            {
                return lastResult ?? Language.Pick("measuring", "計測中");
            }
        }
    }

    public static void Reset()
    {
        lock (statsLock)
        {
            period.Reset();
            sinceLastFrame.Reset();
            lastResult = null;
        }
    }

    /// <summary>Current time in milliseconds, from the clock that Windows uses for the captured frames.</summary>
    public static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <param name="frameTime">When the original window displayed this frame, if known.</param>
    /// <param name="direct">Whether the frame was displayed without moving it out of the video memory.</param>
    public static void FrameDisplayed(double? frameTime, bool direct)
    {
        lock (statsLock)
        {
            if (!period.IsRunning || direct != displayedDirectly)
            {
                displayedDirectly = direct;
                sinceLastFrame.Restart();
                StartPeriod();
                return;
            }
            if (frameTime.HasValue)
            {
                delays.Add(Now - frameTime.Value);
            }
            frames++;
            longestGap = Math.Max(longestGap, sinceLastFrame.Elapsed.TotalMilliseconds);
            sinceLastFrame.Restart();
            if (period.ElapsedMilliseconds >= LOG_INTERVAL_MS)
            {
                // Same scale as the task manager
                double load = (GetProcessorTime() - processorTime).TotalMilliseconds / period.ElapsedMilliseconds / Environment.ProcessorCount;
                string delay = delays.Count == 0 ? "" : Language.Pick(", delay ", ", 遅れ ") + $"{delays.Average():F0} ms";
                lastResult = $"{frames / period.Elapsed.TotalSeconds:F1} fps, "
                    + Language.Pick("longest gap", "最長の間隔") + $" {longestGap:F0} ms{delay}, CPU {load:P1}, "
                    + (direct ? Language.Pick("lighter drawing", "描画 軽い方式") : Language.Pick("original drawing", "描画 従来の方式"));
                Logger.Log("Displayed frames: " + lastResult);
                StartPeriod();
            }
        }
    }

    private static void StartPeriod()
    {
        period.Restart();
        frames = 0;
        longestGap = 0;
        delays.Clear();
        processorTime = GetProcessorTime();
    }

    private static TimeSpan GetProcessorTime()
    {
        using Process process = Process.GetCurrentProcess();
        return process.TotalProcessorTime;
    }
}

/// <summary>Waits until the time of the next frame. Delays are not accumulated.</summary>
internal sealed class FramePacer
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double nextFrame;

    public void WaitForNextFrame(int framerate)
    {
        double interval = 1000.0 / framerate;
        nextFrame += interval;
        double wait = nextFrame - clock.Elapsed.TotalMilliseconds;
        if (wait < -interval)
        {
            // Too late, don't try to recover the lost frames
            nextFrame = clock.Elapsed.TotalMilliseconds;
        }
        else if (wait >= 1)
        {
            Thread.Sleep((int)wait);
        }
    }
}

/// <summary>
/// By default, Windows can delay Thread.Sleep up to 16 ms, and saves energy in programs that are behind other windows.
/// Both things cause an irregular video.
/// </summary>
internal static class PreciseTimers
{
    private const int PROCESS_POWER_THROTTLING = 4;
    private const uint EXECUTION_SPEED = 1;
    private const uint IGNORE_TIMER_RESOLUTION = 4;

    public static void Enable()
    {
        _ = timeBeginPeriod(1);
        // Not supported in old versions of Windows, ignore the result
        PowerThrottlingState state = new() { Version = 1, ControlMask = EXECUTION_SPEED | IGNORE_TIMER_RESOLUTION, StateMask = 0 };
        bool ok = SetProcessInformation(GetCurrentProcess(), PROCESS_POWER_THROTTLING, ref state, Marshal.SizeOf(state));
        Logger.Log("Precise timers in the background: " + ok);
    }

    public static void Disable()
    {
        _ = timeEndPeriod(1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("winmm.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint timeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint timeEndPeriod(uint milliseconds);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, int size);
}
