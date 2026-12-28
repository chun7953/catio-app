using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

using DiscordAudioStream.AudioCapture;
using DiscordAudioStream.Properties;

namespace DiscordAudioStream;

/// <summary>Part of the menu that shows who hears the game and the cat: the user, the viewers, or both.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The table disposes its controls")]
internal sealed class AudioTable : ToolStripControlHost
{
    // Used when a value can't be changed or isn't known
    private const string NOTHING = "–";

    private readonly Label userHeader = CreateLabel();
    private readonly Label streamHeader = CreateLabel();
    private readonly Label volumeHeader = CreateLabel();
    private readonly Label gameName = CreateLabel(AnchorStyles.Left);
    private readonly Label catName = CreateLabel(AnchorStyles.Left);
    private readonly Label gameVolume = CreateLabel();
    private readonly Label catVolume = CreateLabel();
    private readonly CheckBox catForUser;
    private readonly CheckBox gameInStream;
    private readonly CheckBox catInStream;

    /// <summary>The actions must change the settings, the table displays them after calling Refresh.</summary>
    public AudioTable(Action toggleCatForUser, Action toggleGameInStream, Action toggleCatInStream) : base(CreatePanel())
    {
        ToggleCatForUser = toggleCatForUser;
        ToggleGameInStream = toggleGameInStream;
        ToggleCatInStream = toggleCatInStream;
        catForUser = CreateCheckBox(toggleCatForUser);
        gameInStream = CreateCheckBox(toggleGameInStream);
        catInStream = CreateCheckBox(toggleCatInStream);

        // The user always hears the game, it is changed in the game itself
        Label gameForUser = CreateLabel();
        gameForUser.Text = NOTHING;
        Control?[][] cells =
        {
            new Control?[] { null, userHeader, streamHeader, volumeHeader },
            new Control?[] { gameName, gameForUser, gameInStream, gameVolume },
            new Control?[] { catName, catForUser, catInStream, catVolume },
        };
        TableLayoutPanel panel = (TableLayoutPanel)Control;
        for (int row = 0; row < cells.Length; row++)
        {
            for (int column = 0; column < cells[row].Length; column++)
            {
                if (cells[row][column] is Control cell)
                {
                    panel.Controls.Add(cell, column, row);
                }
            }
        }
        BackColor = ProfessionalColors.ToolStripDropDownBackground;
        AutoSize = true;
    }

    // The guide has the same settings

    public Action ToggleCatForUser { get; }
    public Action ToggleGameInStream { get; }
    public Action ToggleCatInStream { get; }

    /// <summary>What was displayed the last time. Null if it isn't known.</summary>
    public string? GameVolume => GetVolume(gameVolume);
    public string? CatVolume => GetVolume(catVolume);

    public void RefreshTexts()
    {
        userHeader.Text = Language.Pick("You", "自分");
        streamHeader.Text = Language.Pick("Stream", "配信");
        volumeHeader.Text = Language.Pick("Last 10 s", "直近10秒");
        gameName.Text = Language.Pick("Game", "ゲーム");
        catName.Text = Words.CapitalCat;
        // For screen readers
        catForUser.AccessibleName = Language.Pick($"You hear the {Words.Cat}", $"{Words.Cat}の音が自分に聞こえる");
        gameInStream.AccessibleName = Language.Pick("The stream contains the game audio", "ゲームの音を配信に入れる");
        catInStream.AccessibleName = Language.Pick($"The stream contains the {Words.Cat} audio", $"{Words.Cat}の音を配信に入れる");
    }

    public void RefreshChecks()
    {
        catForUser.Checked = !Settings.Default.SilenceCat;
        gameInStream.Checked = Settings.Default.StreamGameAudio;
        catInStream.Checked = Settings.Default.StreamCatAudio;
    }

    /// <param name="game">Volume in the stream. Null if there is no stream.</param>
    /// <param name="cat">Same as the previous one.</param>
    public void RefreshVolumes(RecentPeak? game, RecentPeak? cat)
    {
        gameVolume.Text = GetPercent(Settings.Default.StreamGameAudio ? game : null);
        catVolume.Text = GetPercent(Settings.Default.StreamCatAudio ? cat : null);
    }

    private static string? GetVolume(Label label)
    {
        return label.Text is "" or NOTHING ? null : label.Text;
    }

    private static string GetPercent(RecentPeak? volume)
    {
        // Something that can be heard must not be displayed as zero
        return volume == null ? NOTHING : ((int)Math.Ceiling(volume.Value * 100)).ToString(CultureInfo.InvariantCulture) + "%";
    }

    private static TableLayoutPanel CreatePanel()
    {
        return new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 4, RowCount = 3, Padding = new Padding(0, 4, 8, 4) };
    }

    private static Label CreateLabel(AnchorStyles anchor = AnchorStyles.None)
    {
        return new() { AutoSize = true, Anchor = anchor, Margin = new Padding(8, 4, 8, 4), UseMnemonic = false };
    }

    private static CheckBox CreateCheckBox(Action toggle)
    {
        // It has no text, so the margin is the only space around it
        CheckBox box = new() { AutoSize = true, AutoCheck = false, Anchor = AnchorStyles.None, Margin = new Padding(8, 4, 8, 4) };
        box.Click += (sender, e) => toggle();
        return box;
    }
}
