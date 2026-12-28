using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DiscordAudioStream;

/// <summary>Draws the balls of yarn. The sizes are pixels of a screen without display scaling.</summary>
internal sealed class YarnPicture : IDisposable
{
    /// <param name="Progress">0 is before leaving the icon, 1 is when all of them have arrived.</param>
    /// <param name="Angles">How much each ball has turned, in degrees.</param>
    /// <param name="Hovered">Ball that is a bit larger, or NOTHING.</param>
    /// <param name="Empty">One bit for each ball that can't be used.</param>
    /// <param name="Label">Text above the balls, it can be empty.</param>
    /// <param name="Inverted">Black on yellow instead of yellow on black.</param>
    public sealed record Pose(float Progress, IReadOnlyList<float> Angles, int Hovered, int Empty, string Label, bool Inverted);

    public const int NOTHING = -1;
    public const int COUNT = 4;

    // Including the white border, that is half as thick as the one of the cat. It is part of the images
    private const float RADIUS = 149 / 12f;
    private const float PRESS_MARGIN = 3;
    private const float HOVER_SCALE = 1.12f;

    // They are placed around the icon
    private const float DISTANCE = 56;
    private const float FIRST_ANGLE = -147;
    private const float ANGLE_STEP = 38;
    private const float TASKBAR_MARGIN = 3;

    // Part of the animation between the start of a ball and the next one
    private const float DELAY = 0.14f;
    private const float ROLL_DEGREES = 540;

    private const int WIDTH = 240;
    private const int LABEL_HEIGHT = 20;
    private const int LABEL_MARGIN = 5;
    private const int BOTTOM_MARGIN = 14;

    // The colors of the icon, and the white of the border of the balls
    private static readonly Color yellow = Color.FromArgb(242, 182, 50);
    private static readonly Color black = Color.FromArgb(28, 29, 34);
    private static readonly Color white = Color.FromArgb(246, 246, 243);
    // All the images have the same shape, and without this they would look like copies
    private static readonly float[] startAngles = { 65, 160, 235, 320 };
    // Windows creates another one each time that it is read
    private static readonly FontFamily labelFont = SystemFonts.MessageBoxFont.FontFamily;

    private readonly float scale;
    private readonly PointF[] places;
    private readonly Bitmap[] balls;
    private readonly Bitmap empty;

    /// <param name="displayScale">1 if the scale of the screen is 100%.</param>
    /// <param name="iconToTaskbar">Pixels from the center of the icon to the top of the taskbar. 0 if it isn't there.</param>
    public YarnPicture(float displayScale, int iconToTaskbar)
    {
        scale = displayScale;
        balls = LoadBalls();
        empty = Load("empty");
        PointF[] offsets = Enumerable.Range(0, COUNT).Select(i =>
        {
            double angle = (FIRST_ANGLE + (ANGLE_STEP * i)) * Math.PI / 180;
            return new PointF((float)Math.Cos(angle) * DISTANCE * scale, (float)Math.Sin(angle) * DISTANCE * scale);
        }).ToArray();
        float radius = RADIUS * scale;
        // The lowest ones must be completely above the taskbar
        float lift = iconToTaskbar == 0 ? 0 : Math.Max(0, offsets.Max(o => o.Y) + radius + iconToTaskbar + (TASKBAR_MARGIN * scale));
        float height = lift - offsets.Min(o => o.Y) + (radius * HOVER_SCALE);

        Icon = new(WIDTH * scale / 2, ((LABEL_HEIGHT + LABEL_MARGIN) * scale) + height);
        Size = new((int)Math.Ceiling(WIDTH * scale), (int)Math.Ceiling(Icon.Y + (BOTTOM_MARGIN * scale)));
        places = offsets.Select(o => new PointF(Icon.X + o.X, Icon.Y - lift + o.Y)).ToArray();
    }

    public Size Size { get; }

    /// <summary>Where the center of the icon has to be. The balls come out of it.</summary>
    public PointF Icon { get; private set; }

    /// <summary>If the picture doesn't fit in the screen, it isn't centered on the icon.</summary>
    public void MoveIcon(float pixels)
    {
        Icon = new(Icon.X + pixels, Icon.Y);
    }

    /// <summary>Area of the balls after they have arrived.</summary>
    public RectangleF Area
    {
        get
        {
            float radius = RADIUS * scale;
            return RectangleF.FromLTRB(places.Min(p => p.X) - radius, places.Min(p => p.Y) - radius, places.Max(p => p.X) + radius, places.Max(p => p.Y) + radius);
        }
    }

    public void Dispose()
    {
        foreach (Bitmap ball in balls)
        {
            ball.Dispose();
        }
        empty.Dispose();
    }

    /// <summary>All of them, without turning them.</summary>
    public static Bitmap[] LoadBalls()
    {
        return Enumerable.Range(1, COUNT).Select(i => Load($"ball{i}")).ToArray();
    }

    private static Bitmap Load(string name)
    {
        using Stream stream = typeof(YarnPicture).Assembly.GetManifestResourceStream($"Yarn.{name}.png");
        using Bitmap image = new(stream);
        // The original would need the stream, and is slower to draw
        Bitmap result = new(image.Width, image.Height, PixelFormat.Format32bppPArgb);
        using Graphics g = Graphics.FromImage(result);
        g.DrawImage(image, 0, 0, image.Width, image.Height);
        return result;
    }

    /// <returns>The ball at this position, or NOTHING. They are far enough from each other.</returns>
    public int FindBall(Point position)
    {
        float radius = (RADIUS + PRESS_MARGIN) * scale;
        return Array.FindIndex(places, p => Square(position.X - p.X) + Square(position.Y - p.Y) <= radius * radius);
    }

    private static float Square(float value)
    {
        return value * value;
    }

    public Bitmap Draw(Pose pose)
    {
        Bitmap result = new(Size.Width, Size.Height, PixelFormat.Format32bppPArgb);
        using Graphics g = Graphics.FromImage(result);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        DrawPressAreas(g);
        for (int i = 0; i < places.Length; i++)
        {
            float duration = 1 - (DELAY * (places.Length - 1));
            float progress = Math.Max(0, Math.Min(1, (pose.Progress - (DELAY * i)) / duration));
            if (progress > 0)
            {
                DrawBall(g, i, progress, pose);
            }
        }
        if (pose.Label.Length > 0)
        {
            DrawLabel(g, pose.Label, pose.Inverted);
        }
        return result;
    }

    // Almost invisible. Without it, clicks next to a ball, or before it arrives, would go to the icon or window behind it
    private void DrawPressAreas(Graphics g)
    {
        using SolidBrush brush = new(Color.FromArgb(1, Color.Black));
        float radius = (RADIUS + PRESS_MARGIN) * scale;
        foreach (PointF place in places)
        {
            g.FillEllipse(brush, place.X - radius, place.Y - radius, radius * 2, radius * 2);
        }
    }

    private void DrawBall(Graphics g, int index, float progress, Pose pose)
    {
        float remaining = 1 - progress;
        // Goes a bit too far and comes back
        const float OVERSHOOT = 1.4f;
        float moved = 1 - (remaining * remaining * (((OVERSHOOT + 1) * remaining) - OVERSHOOT));
        PointF place = places[index];
        Bitmap ball = (pose.Empty & (1 << index)) != 0 ? empty : balls[index];
        float size = scale * Math.Min(1, 0.3f + progress) * (index == pose.Hovered ? HOVER_SCALE : 1);
        float direction = place.X < Icon.X ? -1 : 1;
        float angle = (-direction * remaining * ROLL_DEGREES) + startAngles[index] + pose.Angles[index];

        GraphicsState state = g.Save();
        g.TranslateTransform(Icon.X + ((place.X - Icon.X) * moved), Icon.Y + ((place.Y - Icon.Y) * moved));
        g.ScaleTransform(size, size);
        DrawShadow(g);
        g.RotateTransform(angle);
        g.DrawImage(ball, -RADIUS, -RADIUS, RADIUS * 2, RADIUS * 2);
        g.Restore(state);
    }

    private static void DrawShadow(Graphics g)
    {
        const int STEPS = 4;
        const int ALPHA = 13;
        using SolidBrush brush = new(Color.FromArgb(ALPHA, Color.Black));
        for (int i = 0; i < STEPS; i++)
        {
            float radius = RADIUS - 1 + i;
            g.FillEllipse(brush, 1 - radius, 1.5f - radius, radius * 2, radius * 2);
        }
    }

    private void DrawLabel(Graphics g, string text, bool inverted)
    {
        const float FONT_SIZE = 11;
        const float PADDING = 9;
        const float BORDER = 1.9f;
        float height = (LABEL_HEIGHT - BORDER) * scale;
        using Font font = new(labelFont, FONT_SIZE * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using StringFormat format = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        float width = Math.Min(g.MeasureString(text, font).Width + (PADDING * 2 * scale), Size.Width - (BORDER * 2 * scale));
        RectangleF area = new((Size.Width - width) / 2, BORDER / 2 * scale, width, height);

        using GraphicsPath shape = new();
        shape.AddArc(area.X, area.Y, height, height, 90, 180);
        shape.AddArc(area.Right - height, area.Y, height, height, 270, 180);
        shape.CloseFigure();
        using SolidBrush background = new(inverted ? yellow : black);
        using Pen border = new(white, BORDER * scale);
        g.FillPath(background, shape);
        g.DrawPath(border, shape);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        area.Inflate(-PADDING / 2 * scale, 0);
        using SolidBrush foreground = new(inverted ? black : yellow);
        g.DrawString(text, font, foreground, area, format);
    }
}
