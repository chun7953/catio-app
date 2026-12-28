using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DiscordAudioStream;

/// <summary>Finds out which parts of the program are using the processor.</summary>
internal static class ThreadLoads
{
    public const string CAT_SEARCH = "Cat search";
    public const string CAT_AUDIO_CHECK = "Cat audio check";
    private const string OTHER = "Other";
    private const int MAX_GROUPS = 8;

    private static readonly Dictionary<string, string> japaneseNames = new()
    {
        [OTHER] = "その他",
        ["Window and menu"] = "画面とメニュー",
        ["Drawing"] = "描画",
        ["Picture capture"] = "映像の取り込み",
        ["Audio capture"] = "音の取り込み",
        ["Audio output"] = "音の出力",
        ["Audio check"] = "音の見張り",
        ["Output check"] = "音の出力先の確認",
        ["Game search"] = "ゲームを探す",
        ["Menu lists"] = "メニューの一覧",
        ["Mascot list"] = "マスコットの一覧",
        ["Mascot icon"] = "マスコットのアイコン",
        ["Mascot check"] = "マスコットが映るかの確認",
        ["Yarn windows"] = "毛糸玉の画面を探す",
        ["Guide checks"] = "案内の確認",
    };

    private static readonly ConcurrentDictionary<int, string> names = new();
    private static readonly ConcurrentDictionary<string, TimeSpan> tasks = new();

    /// <summary>Must be called from the thread that will be measured. Several threads can have the same name.</summary>
    public static void Register(string name)
    {
        names[GetCurrentThreadId()] = name;
    }

    /// <summary>Same as Task.Run, but the time that it uses is displayed separately. The function must not be asynchronous.</summary>
    public static Task<T> RunInBackground<T>(string name, Func<T> function)
    {
        return Task.Run(() =>
        {
            TimeSpan start = GetCurrentThreadTime();
            try
            {
                return function();
            }
            finally
            {
                TimeSpan used = GetCurrentThreadTime() - start;
                _ = tasks.AddOrUpdate(name, used, (_, previous) => previous + used);
            }
        });
    }

    public static Task RunInBackground(string name, Action action)
    {
        return RunInBackground(name, () =>
        {
            action();
            return true;
        });
    }

    /// <summary>Blocks the current thread during this time.</summary>
    public static string Measure(int milliseconds)
    {
        Dictionary<int, TimeSpan>? threadsBefore = TryGet(GetTimes);
        Dictionary<string, TimeSpan> tasksBefore = tasks.ToDictionary(t => t.Key, t => t.Value);
        Stopwatch time = Stopwatch.StartNew();
        Thread.Sleep(milliseconds);
        double elapsed = time.Elapsed.TotalMilliseconds;
        Dictionary<int, TimeSpan>? threads = TryGet(GetTimes);
        List<ProcessModule> modules = TryGet(GetModules) ?? new();

        string threadLoads = Language.Pick("Could not be measured", "調べられませんでした");
        if (threads != null && threadsBefore != null)
        {
            IEnumerable<string> loads = threads
                .GroupBy(
                    thread => names.TryGetValue(thread.Key, out string name) ? name : FindModule(thread.Key, modules),
                    thread => (thread.Value - (threadsBefore.TryGetValue(thread.Key, out TimeSpan old) ? old : TimeSpan.Zero)).TotalMilliseconds
                )
                .Select(group => (Name: group.Key, Load: group.Sum() / elapsed))
                .OrderByDescending(group => group.Load)
                .Where((group, index) => index < MAX_GROUPS && group.Load >= 0.001)
                .Select(group => $"{Translate(group.Name)} {group.Load:P1}");
            threadLoads = string.Join(", ", loads) + Language.Pick($" (100% = 1 of the {Environment.ProcessorCount} cores)", $"（1コア＝100%、全{Environment.ProcessorCount}コア）");
        }
        IEnumerable<string> taskLoads = tasks
            .Select(t => (Name: t.Key, Time: t.Value - (tasksBefore.TryGetValue(t.Key, out TimeSpan old) ? old : TimeSpan.Zero)))
            .Select(t => $"{Translate(t.Name)} {t.Time.TotalMilliseconds / elapsed:P1}");
        return threadLoads + Language.Pick("\n  - Background work: ", "\n  - 裏の作業: ") + string.Join(", ", taskLoads);
    }

    private static string Translate(string name)
    {
        return name switch
        {
            CAT_SEARCH => Language.Pick($"{Words.CapitalCat} search", $"{Words.Cat}を探す"),
            CAT_AUDIO_CHECK => Language.Pick($"{Words.CapitalCat} audio check", $"{Words.Cat}の音の見張り"),
            _ => Language.IsJapanese && japaneseNames.TryGetValue(name, out string japanese) ? japanese : name,
        };
    }

    private static T? TryGet<T>(Func<T> function) where T : class
    {
        try
        {
            return function();
        }
        catch (Exception e)
        {
            Logger.Log(e);
            return null;
        }
    }

    // The threads that this program has not created itself. Name of the file that has started them
    private static string FindModule(int threadId, List<ProcessModule> modules)
    {
        const int QUERY_INFORMATION = 0x40;
        const int START_ADDRESS = 9;
        IntPtr thread = OpenThread(QUERY_INFORMATION, false, threadId);
        if (thread == IntPtr.Zero)
        {
            return OTHER;
        }
        try
        {
            if (NtQueryInformationThread(thread, START_ADDRESS, out IntPtr address, IntPtr.Size, IntPtr.Zero) != 0)
            {
                return OTHER;
            }
            long start = address.ToInt64();
            return modules
                .Find(m => start >= m.BaseAddress.ToInt64() && start < m.BaseAddress.ToInt64() + m.ModuleMemorySize)
                ?.ModuleName ?? OTHER;
        }
        finally
        {
            _ = CloseHandle(thread);
        }
    }

    private static List<ProcessModule> GetModules()
    {
        using Process process = Process.GetCurrentProcess();
        return process.Modules.Cast<ProcessModule>().ToList();
    }

    private static TimeSpan GetCurrentThreadTime()
    {
        return GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user) ? new(kernel + user) : TimeSpan.Zero;
    }

    private static Dictionary<int, TimeSpan> GetTimes()
    {
        Dictionary<int, TimeSpan> result = new();
        using Process process = Process.GetCurrentProcess();
        foreach (ProcessThread thread in process.Threads)
        {
            using (thread)
            {
                try
                {
                    result[thread.Id] = thread.TotalProcessorTime;
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It has just finished
                }
            }
        }
        return result;
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetCurrentThreadId();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr OpenThread(int access, bool inherit, int threadId);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryInformationThread(IntPtr thread, int type, out IntPtr value, int size, IntPtr returnedSize);
}
