using System.Drawing;
using System.Windows.Forms;

using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>Lets the user switch what is being streamed with balls of yarn, that come out when the cat hits the icon. Discord continues sharing the same window.</summary>
internal sealed class YarnSwitcher : IDisposable
{
    private readonly YarnMenu menu = new();
    private readonly YarnForm form;
    // It may not be one of the games that start automatically
    private YarnTargets.Target? selected;

    /// <param name="getStreamedWindow">The window that is being streamed now, or null.</param>
    /// <param name="switchTo">Called to stream another window, returns whether it is being streamed now.</param>
    /// <param name="stop">Called to close the stream window.</param>
    public YarnSwitcher(Func<HWND?> getStreamedWindow, Func<HWND, bool> switchTo, Action stop)
    {
        form = new(
            getStreamedWindow,
            target =>
            {
                bool streaming = switchTo(target.Window);
                if (streaming)
                {
                    selected = target;
                }
                return streaming;
            },
            stop
        );
    }

    public ToolStripMenuItem Menu => menu;

    /// <summary>Items that are turned on and off.</summary>
    public ToolStripMenuItem[] Toggles => new[] { menu.InvertLabelsItem };

    /// <summary>Whether the last window that has been streamed was selected with them.</summary>
    public bool HasSelected => selected != null;

    public string SelectedTitle => selected?.Title ?? "";

    /// <summary>The ball of the window that has been selected with them, or null.</summary>
    public int? SelectedBall => selected == null ? null : YarnTargets.FindBall(selected.File);

    public static bool HasAny => YarnTargets.HasAny;

    /// <summary>The only assigned window that is open now. Null if there are several, because it would be a guess.</summary>
    public static (HWND Window, string Title)? FindOnlyWindow()
    {
        List<YarnTargets.Target> ready = YarnTargets.Find().Where(t => t.State == YarnTargets.State.Ready).ToList();
        return ready.Count == 1 ? (ready[0].Window, ready[0].Title) : null;
    }

    public void ForgetSelected()
    {
        selected = null;
    }

    public void RefreshChecks()
    {
        menu.RefreshChecks();
    }

    public void RefreshTexts()
    {
        menu.RefreshTexts();
    }

    public void RefreshBalls(IReadOnlyList<MenuLists.GameWindow> windows)
    {
        YarnTargets.AdoptWatchedGames();
        menu.RefreshBalls(windows);
    }

    /// <param name="icon">The icon that has been clicked, they appear next to it.</param>
    public void Toggle(NotifyIcon icon)
    {
        form.Toggle(TrayIconLocation.Find(icon));
    }

    /// <summary>Whether the balls are out of the icon.</summary>
    public bool IsOut => form.IsOut;

    /// <summary>The same with the icon of the guide.</summary>
    public void ToggleAt(Point icon, float zoom)
    {
        form.Toggle(icon, zoom);
    }

    public void RollBack()
    {
        form.RollBack();
    }

    public void Dispose()
    {
        form.Dispose();
        menu.Dispose();
    }
}
