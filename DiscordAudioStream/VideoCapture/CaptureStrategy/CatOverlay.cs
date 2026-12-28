using System.Diagnostics;
using System.Drawing;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

/// <summary>
/// Finds the transparent window where the cat is drawn, and captures it preserving its transparency.
/// </summary>
internal sealed class CatOverlay : IDisposable
{
    private const int SEARCH_INTERVAL_MS = 500;
    private const int CHECK_INTERVAL_MS = 2000;
    private const int RETRY_AFTER_ERROR_MS = 5000;
    private const int RETRY_OPAQUE_MS = 30_000;

    private static volatile HashSet<uint> catProcesses = new();
    private static bool warningShown;

    private readonly Stopwatch timeSinceSearch = new();
    private int searchDelay;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    // Windows that can't be captured, and when to try it again
    private readonly Dictionary<HWND, long> rejected = new();

    private OverlayWindow? overlay;
    private double scale = 1;
    private Rectangle windowArea;
    private GpuPainter? painter;

    /// <summary>Whether the program of the cat doesn't allow capturing it ("Show in screenshots" is disabled).</summary>
    public static bool IsExcluded { get; private set; }

    /// <summary>The same as IsExcluded, but it can be used without a stream.</summary>
    /// <returns>Null if the cat is not on the screen.</returns>
    public static bool? CheckExclusion()
    {
        catProcesses = Companion.FindProcesses();
        if (catProcesses.Count == 0)
        {
            return null;
        }
        using CatOverlay search = new() { windowArea = System.Windows.Forms.SystemInformation.VirtualScreen };
        HWND found = search.SearchWindow();
        return found.IsNull ? null : IsExcludedWindow(found);
    }

    private static bool IsExcludedWindow(HWND window)
    {
        return PInvoke.GetWindowDisplayAffinity(window, out uint affinity) && affinity != 0;
    }

    public static bool IsCatProcess(uint processId)
    {
        return catProcesses.Contains(processId);
    }

    /// <summary>If not null, the images stay in the video memory.</summary>
    public void SetPainter(GpuPainter? newPainter)
    {
        // The old image can't be used anymore, a new capture always provides another one
        CloseCapture();
        timeSinceSearch.Reset();
        painter = newPainter;
    }

    /// <param name="newWindowArea">Where the streamed window is in the screen.</param>
    /// <param name="newScale">Size of the stream, compared to the one of the window.</param>
    /// <returns>True if the cat has changed since the last call.</returns>
    public bool Update(Rectangle newWindowArea, double newScale)
    {
        bool changed = newWindowArea.Location != windowArea.Location;
        windowArea = newWindowArea;
        scale = newScale;
        try
        {
            changed |= FindOverlay();
        }
        catch (Exception e)
        {
            // An error in the cat must not stop the stream
            LogError(e);
            searchDelay = RETRY_AFTER_ERROR_MS;
            timeSinceSearch.Restart();
            CloseCapture();
            ShowWarning(e.Message);
            return true;
        }
        return (overlay != null && Update(overlay)) || changed;
    }

    private bool Update(OverlayWindow window)
    {
        try
        {
            if (window.Update(windowArea, scale) is bool changed)
            {
                return changed;
            }
            Logger.Log($"Window {window.Handle} is not transparent.");
            Reject(window, Edition.IsGeneral ? RETRY_OPAQUE_MS : int.MaxValue);
            if (!Edition.IsGeneral)
            {
                ShowWarning($"The {Words.Cat} window was captured without transparency.");
            }
        }
        catch (Exception e)
        {
            if (!PInvoke.IsWindow(window.Handle))
            {
                Logger.Log("Cat window was closed.");
                CloseCapture();
                return true;
            }
            LogError(e);
            Reject(window, RETRY_AFTER_ERROR_MS);
            ShowWarning(e.Message);
        }
        return true;
    }

    public void Draw(Bitmap frame, Rectangle area)
    {
        overlay?.Draw(frame, area);
    }

    public void Draw(SharpDX.Direct3D11.RenderTargetView target, Size targetSize, Rectangle area)
    {
        overlay?.Draw(target, targetSize, area);
    }

    public void Dispose()
    {
        CloseCapture();
    }

    /// <returns>True if the captured window has changed.</returns>
    private bool FindOverlay()
    {
        if (timeSinceSearch.IsRunning && timeSinceSearch.ElapsedMilliseconds < searchDelay)
        {
            return false;
        }
        searchDelay = SEARCH_INTERVAL_MS;
        timeSinceSearch.Restart();

        foreach (HWND window in rejected.Where(r => r.Value < clock.ElapsedMilliseconds).Select(r => r.Key).ToList())
        {
            _ = rejected.Remove(window);
        }
        catProcesses = Companion.FindProcesses();
        HWND newHandle = catProcesses.Count == 0 ? HWND.Null : SearchWindow();
        IsExcluded = !newHandle.IsNull && IsExcludedWindow(newHandle);
        if (IsExcluded)
        {
            // Windows doesn't provide new images. Without a cat it is easier to notice than with one that doesn't move
            newHandle = HWND.Null;
        }
        if (newHandle == (overlay?.Handle ?? HWND.Null))
        {
            if (overlay != null)
            {
                searchDelay = CHECK_INTERVAL_MS;
            }
            return false;
        }

        CloseCapture();
        if (!newHandle.IsNull)
        {
            overlay = new(newHandle, painter);
        }
        return true;
    }

    private void Reject(OverlayWindow window, int retryMs)
    {
        CloseCapture();
        rejected[window.Handle] = clock.ElapsedMilliseconds + retryMs;
        // There may be another one
        timeSinceSearch.Reset();
    }

    private void CloseCapture()
    {
        overlay?.Dispose();
        overlay = null;
    }

    private HWND SearchWindow()
    {
        _ = PInvoke.GetCursorPos(out Point cursor);
        HWND best = HWND.Null;
        int bestScore = 0;

        _ = PInvoke.EnumWindows(
            (hWnd, lParam) =>
            {
                int score = GetScore(hWnd, cursor);
                if (score > bestScore)
                {
                    best = hWnd;
                    bestScore = score;
                }
                return true;
            },
            IntPtr.Zero
        );
        return best;
    }

    // The settings window belongs to the same process, but it is not topmost or click-through
    private int GetScore(HWND hWnd, Point cursor)
    {
        if (rejected.ContainsKey(hWnd) || !IsCatProcess(WindowGeometry.GetProcessId(hWnd)) || !CompanionList.IsOverlay(hWnd))
        {
            return 0;
        }
        Rectangle bounds = WindowGeometry.GetFrameBounds(hWnd);
        if (!bounds.IntersectsWith(windowArea))
        {
            return 0;
        }
        WINDOW_EX_STYLE style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hWnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        return (style.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT) ? 2 : 0) + (bounds.Contains(cursor) ? 2 : 1);
    }

    private static void LogError(Exception e)
    {
        Logger.EmptyLine();
        Logger.Log("Failed to capture the cat, retrying later.");
        Logger.Log(e);
    }

    private static void ShowWarning(string reason)
    {
        Logger.Log("Cat is not available: " + reason);
        if (warningShown)
        {
            return;
        }
        warningShown = true;
        // Don't block the capture thread
        new Thread(() => ShowMessage.Warning()
            .Title(Language.Pick($"{Words.CapitalCat} not captured", $"{Words.Cat}を取り込めません"))
            .Text(Language.Pick($"The window will be streamed without the {Words.Cat}.", $"{Words.Cat}なしで配信します。"))
            .Text(reason)
            .Show())
        { IsBackground = true }.Start();
    }
}
