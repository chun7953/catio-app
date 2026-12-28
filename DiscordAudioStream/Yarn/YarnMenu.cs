using System.Windows.Forms;

using DiscordAudioStream.Properties;

namespace DiscordAudioStream;

/// <summary>Submenu to choose the window of each ball of yarn.</summary>
internal sealed class YarnMenu : ToolStripMenuItem
{
    private readonly ToolStripMenuItem[] ballItems = Enumerable.Range(0, YarnTargets.COUNT).Select(_ => new ToolStripMenuItem()).ToArray();

    public YarnMenu()
    {
        InvertLabelsItem.Click += (sender, e) => Settings.Default.InvertYarnLabels = !Settings.Default.InvertYarnLabels;
        _ = DropDownItems.Add(InvertLabelsItem);
        _ = DropDownItems.Add(new ToolStripSeparator());
        DropDownItems.AddRange(ballItems);
        foreach (ToolStripMenuItem ballItem in ballItems)
        {
            ResidentMode.OpenOnHover(ballItem);
        }
    }

    /// <summary>Whether the black and the yellow of the names are swapped.</summary>
    public ToolStripMenuItem InvertLabelsItem { get; } = new();

    public void RefreshChecks()
    {
        InvertLabelsItem.Checked = Settings.Default.InvertYarnLabels;
    }

    public void RefreshTexts()
    {
        Text = Language.Pick("Balls of yarn", "毛糸玉");
        InvertLabelsItem.Text = Language.Pick("Swap the colors of the names (black and yellow)", "名前の色を逆にする（黒と黄色）");
    }

    public void RefreshBalls(IReadOnlyList<MenuLists.GameWindow> windows)
    {
        for (int i = 0; i < ballItems.Length; i++)
        {
            RefreshBall(i, windows);
        }
    }

    private void RefreshBall(int ball, IReadOnlyList<MenuLists.GameWindow> windows)
    {
        ToolStripMenuItem ballItem = ballItems[ball];
        bool assigned = YarnTargets.GetFile(ball).Length > 0;
        bool automatic = YarnTargets.StartsAutomatically(ball);
        ballItem.Text = $"{ball + 1}: " + (assigned ? ResidentMode.GetShortTitle(YarnTargets.GetTitle(ball)) : Language.Pick("empty", "空き"))
            + (automatic ? Language.Pick(" (automatic)", "（自動）") : "");
        ResidentMode.ClearItems(ballItem);
        if (assigned)
        {
            ToolStripMenuItem automaticItem = new(Language.Pick("Open the stream window when it starts", "この画面を開いたら、自動で映す")) { Checked = automatic };
            automaticItem.Click += (sender, e) => YarnTargets.ToggleAutomaticStart(ball);
            ToolStripMenuItem clearItem = new(Language.Pick("Remove from this ball", "この玉の登録を消す"));
            clearItem.Click += (sender, e) => YarnTargets.Clear(ball);
            ballItem.DropDownItems.AddRange(new ToolStripItem[] { automaticItem, clearItem, new ToolStripSeparator() });
        }
        if (windows.Count > 0)
        {
            string header = assigned ? Language.Pick("Change to another window:", "別の画面に変える:") : Language.Pick("Select a window for this ball:", "この玉に登録する画面を選ぶ:");
            _ = ballItem.DropDownItems.Add(new ToolStripMenuItem(header) { Enabled = false });
        }
        foreach (MenuLists.GameWindow window in windows)
        {
            ToolStripMenuItem item = new(ResidentMode.GetShortTitle(window.Title)) { ToolTipText = window.Filename };
            item.Click += (sender, e) => YarnTargets.Assign(ball, window.Handle, window.Filename, window.Title);
            _ = ballItem.DropDownItems.Add(item);
        }
        if (windows.Count == 0)
        {
            _ = ballItem.DropDownItems.Add(new ToolStripMenuItem(Language.Pick("Open the window that you want to stream first", "先に、映したい画面を開いてください")) { Enabled = false });
        }
    }
}
