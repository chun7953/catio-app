using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DiscordAudioStream;

/// <summary>Button with round ends, for the guide.</summary>
internal sealed class PillButton : Button
{
    private bool hovered;

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    /// <summary>Whether it is the one that should be pressed.</summary>
    public bool Main { get; set; }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        Graphics g = pevent.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF box = new(1, 1, Width - 3, Height - 3);
        Color color = Main ? GuideArt.Yellow : Color.White;
        GuideArt.DrawBox(g, box, Height, hovered ? ControlPaint.Light(color, 0.4f) : color, Main ? null : GuideArt.Yellow, borderWidth: 1.5f);
        if (Focused && ShowFocusCues)
        {
            RectangleF inside = RectangleF.Inflate(box, -3, -3);
            using GraphicsPath path = GuideArt.CreateRoundedBox(inside, Height);
            using Pen pen = new(GuideArt.Black) { DashStyle = DashStyle.Dot };
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, GuideArt.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}
