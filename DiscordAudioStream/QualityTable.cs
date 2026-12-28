using System.Drawing;
using System.Windows.Forms;

using DiscordAudioStream.Properties;
using DiscordAudioStream.VideoCapture;

namespace DiscordAudioStream;

/// <summary>Part of the menu that selects the size and the framerate of the stream, separately.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The table disposes its controls")]
internal sealed class QualityTable : ToolStripControlHost
{
    // Change the values here to adjust the options of the menu
    private static readonly (ScaleMode Scale, string Name)[] sizes = { (ScaleMode.Fixed720p, "720p"), (ScaleMode.Fixed1080p, "1080p") };
    private static readonly int[] framerates = { 30, 60 };

    private readonly Label sizeName = CreateLabel();
    private readonly Label framerateName = CreateLabel();
    private readonly CheckBox[] sizeBoxes;
    private readonly CheckBox[] framerateBoxes;

    /// <param name="controller">Changes the settings and the stream.</param>
    /// <param name="refresh">Called after a change. It must call RefreshChecks.</param>
    public QualityTable(MainController controller, Action refresh) : base(CreatePanel())
    {
        void Select(ScaleMode scale, int framerate)
        {
            controller.SetQuality(scale, framerate);
            refresh();
        }
        // Exactly one of each row is always checked
        sizeBoxes = sizes.Select(s => CreateCheckBox(s.Name, () => Select(s.Scale, Settings.Default.CaptureFramerate))).ToArray();
        framerateBoxes = framerates.Select(f => CreateCheckBox($"{f} fps", () => Select((ScaleMode)Settings.Default.ScaleIndex, f))).ToArray();

        TableLayoutPanel panel = (TableLayoutPanel)Control;
        AddRow(panel, 0, sizeName, sizeBoxes);
        AddRow(panel, 1, framerateName, framerateBoxes);
        BackColor = ProfessionalColors.ToolStripDropDownBackground;
        AutoSize = true;
    }

    // Displayed below the table

    public ToolStripLabel DiscordAdvice { get; } = new() { Margin = new Padding(0, 1, 16, 2) };
    public ToolStripLabel VideoAdvice { get; } = new() { Margin = new Padding(0, 1, 16, 4) };

    /// <summary>For example, "1080p, 60 fps".</summary>
    public static string Current
    {
        get
        {
            string size = sizes.FirstOrDefault(s => (int)s.Scale == Settings.Default.ScaleIndex).Name ?? "?";
            return size + Language.Pick(", ", "・") + $"{Settings.Default.CaptureFramerate} fps";
        }
    }

    public void RefreshTexts()
    {
        sizeName.Text = Language.Pick("Size", "大きさ");
        framerateName.Text = Language.Pick("Smoothness", "なめらかさ");
        DiscordAdvice.Text = Language.Pick("For Discord: 720p, 30 fps", "Discordの目安: 720p・30 fps");
        VideoAdvice.Text = Language.Pick("For OBS and YouTube: 1080p, 60 fps", "OBS・YouTubeの目安: 1080p・60 fps");
    }

    public void RefreshChecks()
    {
        for (int i = 0; i < sizes.Length; i++)
        {
            sizeBoxes[i].Checked = (int)sizes[i].Scale == Settings.Default.ScaleIndex;
        }
        for (int i = 0; i < framerates.Length; i++)
        {
            framerateBoxes[i].Checked = framerates[i] == Settings.Default.CaptureFramerate;
        }
    }

    private static void AddRow(TableLayoutPanel panel, int row, Label name, CheckBox[] boxes)
    {
        panel.Controls.Add(name, 0, row);
        for (int i = 0; i < boxes.Length; i++)
        {
            panel.Controls.Add(boxes[i], i + 1, row);
        }
    }

    private static TableLayoutPanel CreatePanel()
    {
        return new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, RowCount = 2, Padding = new Padding(0, 4, 8, 4) };
    }

    private static Label CreateLabel()
    {
        return new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 4, 8, 4), UseMnemonic = false };
    }

    private static CheckBox CreateCheckBox(string text, Action select)
    {
        CheckBox box = new() { Text = text, AutoSize = true, AutoCheck = false, Anchor = AnchorStyles.Left, Margin = new Padding(8, 4, 8, 4) };
        box.Click += (sender, e) => select();
        return box;
    }
}
