using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

using Windows.Win32;

namespace DiscordAudioStream;

/// <summary>
/// A message in the corner of the screen that disappears by itself. The notifications of Windows can't be used: it hides them
/// while a window covers the screen, and the ones of some mascots always do.
/// </summary>
internal sealed class Toast : Form
{
    private const int WS_EX_TOPMOST = 0x8;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const float DEFAULT_DPI = 96;
    private const TextFormatFlags FLAGS = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    // Pixels of a screen without display scaling
    private const int WIDTH = 360;
    private const int MARGIN = 12;
    private const int PADDING = 14;
    private const int PICTURE_SIZE = 32;
    private const int TITLE_GAP = 4;
    private const int RADIUS = 12;
    // It may be hidden, and appear later
    private const int TASKBAR_HEIGHT = 48;

    // The first one is at the bottom
    private static readonly List<Toast> opened = new();

    private readonly string title;
    private readonly string message;
    private readonly bool warning;
    private readonly float scale;
    private readonly Font textFont;
    private readonly Font titleFont;
    private readonly Bitmap picture;
    private readonly System.Windows.Forms.Timer timer;

    /// <summary>The icon is next to the text, unless it is a warning.</summary>
    public static void Display(Icon icon, int durationMs, string title, string message, bool warning = false)
    {
        // The new one has the current details
        opened.Find(t => t.title == title)?.Close();
        Toast toast = new(icon, durationMs, title, message, warning);
        opened.Add(toast);
        PlaceAll();
        toast.Show();
    }

    private Toast(Icon icon, int durationMs, string title, string message, bool warning)
    {
        this.title = title;
        this.message = message;
        this.warning = warning;
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = GuideArt.Background;
        Cursor = Cursors.Hand;
        // The scaling is the one of the screen where it is
        Location = Screen.PrimaryScreen.WorkingArea.Location;
        uint dpi = PInvoke.GetDpiForWindow(this.HWnd());
        scale = dpi > 0 ? dpi / DEFAULT_DPI : 1;

        FontFamily family = SystemFonts.MessageBoxFont.FontFamily;
        titleFont = new(family, 14 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        textFont = new(family, 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using (Icon large = new(icon, new Size(ToPixels(PICTURE_SIZE), ToPixels(PICTURE_SIZE))))
        {
            picture = large.ToBitmap();
        }
        int height = Math.Max(TextTop + MeasureHeight(message, textFont), ToPixels(PADDING + PICTURE_SIZE)) + ToPixels(PADDING);
        ClientSize = new(ToPixels(WIDTH), height);
        using (GraphicsPath shape = GuideArt.CreateRoundedBox(new(0, 0, Width, Height), RADIUS * scale))
        {
            Region = new(shape);
        }

        timer = new() { Interval = durationMs };
        timer.Tick += (sender, e) =>
        {
            // It is being read
            if (!Bounds.Contains(Cursor.Position))
            {
                Close();
            }
        };
        timer.Start();
    }

    // The game must keep receiving the keyboard
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            // Programs that share windows, such as Discord, don't list the tool windows
            CreateParams result = base.CreateParams;
            result.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return result;
        }
    }

    private int TextLeft => ToPixels(PADDING + PICTURE_SIZE + PADDING);

    private int TextWidth => ToPixels(WIDTH - PADDING) - TextLeft;

    private int TextTop => ToPixels(PADDING) + MeasureHeight(title, titleFont) + ToPixels(TITLE_GAP);

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        timer.Stop();
        _ = opened.Remove(this);
        PlaceAll();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath shape = GuideArt.CreateRoundedBox(new(scale, scale, Width - (2 * scale), Height - (2 * scale)), RADIUS * scale))
        using (Pen pen = new(GuideArt.Yellow, 2 * scale))
        {
            g.DrawPath(pen, shape);
        }
        if (warning)
        {
            float center = (PADDING + (PICTURE_SIZE / 2)) * scale;
            GuideArt.DrawMark(g, new(center, center), scale * 1.3f, done: false);
        }
        else
        {
            g.DrawImage(picture, ToPixels(PADDING), ToPixels(PADDING), ToPixels(PICTURE_SIZE), ToPixels(PICTURE_SIZE));
        }
        TextRenderer.DrawText(g, title, titleFont, new Rectangle(TextLeft, ToPixels(PADDING), TextWidth, Height), GuideArt.Black, FLAGS);
        TextRenderer.DrawText(g, message, textFont, new Rectangle(TextLeft, TextTop, TextWidth, Height), GuideArt.Black, FLAGS);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            timer.Dispose();
            titleFont.Dispose();
            textFont.Dispose();
            picture.Dispose();
        }
    }

    private static void PlaceAll()
    {
        Screen screen = Screen.PrimaryScreen;
        int right = screen.WorkingArea.Right;
        int? bottom = null;
        foreach (Toast toast in opened)
        {
            int margin = toast.ToPixels(MARGIN);
            bottom ??= Math.Min(screen.WorkingArea.Bottom, screen.Bounds.Bottom - toast.ToPixels(TASKBAR_HEIGHT));
            toast.Location = new(right - margin - toast.Width, bottom.Value - margin - toast.Height);
            bottom = toast.Top;
        }
    }

    private int MeasureHeight(string text, Font font)
    {
        // The same as when it is drawn, or else the lines may be different
        using Graphics g = CreateGraphics();
        return TextRenderer.MeasureText(g, text, font, new Size(TextWidth, int.MaxValue), FLAGS).Height;
    }

    private int ToPixels(float pixels)
    {
        return (int)Math.Round(pixels * scale);
    }
}
