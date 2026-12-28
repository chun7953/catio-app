using System.Drawing;
using System.Windows.Forms;

namespace DiscordAudioStream;

/// <summary>
/// Displays a message in front of the other windows, even while playing. Unlike a message box, everything else can be
/// used without closing it.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The form disposes its controls")]
internal sealed class NoticeForm : Form
{
    private const int WS_EX_TOPMOST = 0x8;
    private const int TEXT_WIDTH_IN_LINES = 30;

    private static readonly Dictionary<string, NoticeForm> opened = new();

    private readonly string message;
    private bool accepted;

    /// <summary>If the same message is already open, it is replaced.</summary>
    public static void Display(string title, string message, Icon icon)
    {
        _ = Ask(title, message, icon, acceptText: null, closeText: Language.Pick("Close", "閉じる"));
    }

    /// <returns>Whether the user has pressed the button to accept. False if the message was closed in any other way.</returns>
    public static Task<bool> Ask(string title, string message, Icon icon, string? acceptText, string closeText)
    {
        if (opened.TryGetValue(title, out NoticeForm previous))
        {
            previous.Close();
        }
        TaskCompletionSource<bool> result = new();
        NoticeForm notice = new(title, message, icon, acceptText, closeText);
        opened[title] = notice;
        notice.FormClosed += (sender, e) =>
        {
            _ = opened.Remove(title);
            _ = result.TrySetResult(notice.accepted);
        };
        notice.Show();
        return result.Task;
    }

    private NoticeForm(string title, string message, Icon icon, string? acceptText, string closeText)
    {
        this.message = message;
        Text = title;
        Icon = icon;
        Font = SystemFonts.MessageBoxFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        KeyPreview = true;

        Label text = new()
        {
            AutoSize = true,
            MaximumSize = new Size(Font.Height * TEXT_WIDTH_IN_LINES, 0),
            Margin = new Padding(3, 3, 3, 15),
            Text = message,
            UseMnemonic = false,
        };
        FlowLayoutPanel buttons = new() { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        buttons.Controls.Add(CreateButton(closeText, accept: false));
        if (acceptText != null)
        {
            buttons.Controls.Add(CreateButton(acceptText, accept: true));
        }
        TableLayoutPanel layout = new() { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(text);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
    }

    // It may appear while playing, the game must keep receiving the keyboard. TopMost would ignore this
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams result = base.CreateParams;
            result.ExStyle |= WS_EX_TOPMOST;
            return result;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
        else if (e.Control && e.KeyCode == Keys.C)
        {
            // The same as in a message box
            try
            {
                Clipboard.SetText(message);
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                Logger.Log("Another program is using the clipboard: " + ex.Message);
            }
        }
    }

    private Button CreateButton(string text, bool accept)
    {
        Button button = new() { Text = text, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
        button.Click += (sender, e) =>
        {
            accepted = accept;
            Close();
        };
        return button;
    }
}
