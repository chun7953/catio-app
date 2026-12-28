using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace DiscordAudioStream;

/// <summary>The pictures of the guide. They are drawn, so that they are sharp in any screen.</summary>
internal static class GuideArt
{
    public static readonly Color Yellow = Color.FromArgb(242, 182, 50);
    public static readonly Color Black = Color.FromArgb(28, 29, 34);
    public static readonly Color Background = Color.FromArgb(255, 248, 230);
    public static readonly Color Green = Color.FromArgb(62, 142, 90);
    public static readonly Color Red = Color.FromArgb(196, 62, 48);
    public static readonly Color Gray = Color.FromArgb(122, 116, 104);
    private static readonly Color sky = Color.FromArgb(150, 202, 226);
    private static readonly Color hill = Color.FromArgb(122, 178, 116);

    // The same shapes as in resources/imgs/icon.svg, which is 32 units wide
    private const float ICON_SIZE = 32;
    private const float EYE_WIDTH = 0.95f;
    private static readonly string[] catShapes =
    {
        "M3.4 20.4 C3.4 16.2 5.7 11.3 7.5 8.3 Q8.3 7 9.4 8 C11 9.4 12.3 10.7 13.2 12.2 L12 18 Z",
        "M28.6 20.4 C28.6 16.2 26.3 11.3 24.5 8.3 Q23.7 7 22.6 8 C21 9.4 19.7 10.7 18.8 12.2 L20 18 Z",
        "M6 25 C6.5 27.4 6.8 29.6 6.9 32 L25.1 32 C25.2 29.6 25.5 27.4 26 25 Z",
    };
    private const string HOUSE = "M14 0.9 Q16 -0.6 18 0.9 L30.4 10.6 Q32 11.9 32 14 L32 27.5 Q32 32 27.5 32 L4.5 32 Q0 32 0 27.5 L0 14 Q0 11.9 1.6 10.6 Z";
    private const string CLOSED_EYES = "M8.4 21.8 Q11.1 25 13.8 21.8 M18.2 21.8 Q20.9 25 23.6 21.8";

    /// <summary>Shape of the icon, 32 units wide.</summary>
    public static GraphicsPath CreateHouse()
    {
        return ParsePath(HOUSE);
    }

    /// <summary>The icon of the program. If it is the house, the picture in it is pale if the eyes are closed.</summary>
    public static void DrawCat(Graphics g, PointF center, float size, bool eyesOpen)
    {
        if (HousePicture.IsUsed)
        {
            HousePicture.Draw(g, center, size, eyesOpen);
            return;
        }
        DrawCatInHouse(g, center, size, eyesOpen);
    }

    private static void DrawCatInHouse(Graphics g, PointF center, float size, bool eyesOpen)
    {
        GraphicsState state = g.Save();
        g.TranslateTransform(center.X - (size / 2), center.Y - (size / 2));
        g.ScaleTransform(size / ICON_SIZE, size / ICON_SIZE);
        using SolidBrush yellow = new(Yellow);
        using SolidBrush black = new(Black);
        using (GraphicsPath house = ParsePath(HOUSE))
        {
            g.FillPath(yellow, house);
        }
        g.FillEllipse(black, 3.4f, 11.2f, 25.2f, 18.4f);
        foreach (string shape in catShapes)
        {
            using GraphicsPath path = ParsePath(shape);
            g.FillPath(black, path);
        }
        if (eyesOpen)
        {
            const float RADIUS = 2.35f;
            using Pen pen = new(Yellow, EYE_WIDTH);
            g.DrawEllipse(pen, 11.1f - RADIUS, 22.8f - RADIUS, RADIUS * 2, RADIUS * 2);
            g.DrawEllipse(pen, 20.9f - RADIUS, 22.8f - RADIUS, RADIUS * 2, RADIUS * 2);
        }
        else
        {
            using Pen pen = new(Yellow, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using GraphicsPath eyes = ParsePath(CLOSED_EYES);
            g.DrawPath(pen, eyes);
        }
        g.Restore(state);
    }

    public static void DrawBall(Graphics g, Image ball, PointF center, float size, float angle)
    {
        GraphicsState state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TranslateTransform(center.X, center.Y);
        g.RotateTransform(angle);
        g.DrawImage(ball, -size / 2, -size / 2, size, size);
        g.Restore(state);
    }

    /// <summary>White box with a tail, whose tip points down to the cat.</summary>
    public static void DrawBubble(Graphics g, RectangleF box, PointF tail, float scale)
    {
        using GraphicsPath path = CreateRoundedBox(box, 16 * scale);
        using GraphicsPath tailPath = new();
        float half = 9 * scale;
        tailPath.AddPolygon(new[] { new PointF(tail.X - half, box.Bottom - scale), new PointF(tail.X + half, box.Bottom - scale), tail });
        using Pen pen = new(Yellow, 2 * scale) { LineJoin = LineJoin.Round };
        g.DrawPath(pen, path);
        g.DrawPath(pen, tailPath);
        g.FillPath(Brushes.White, path);
        g.FillPath(Brushes.White, tailPath);
    }

    public static void DrawBox(Graphics g, RectangleF box, float radius, Color color, Color? border = null, float borderWidth = 1)
    {
        using GraphicsPath path = CreateRoundedBox(box, radius);
        using SolidBrush brush = new(color);
        g.FillPath(brush, path);
        if (border is Color borderColor)
        {
            using Pen pen = new(borderColor, borderWidth);
            g.DrawPath(pen, path);
        }
    }

    /// <summary>A game, that may have the cat in front of it.</summary>
    public static void DrawGame(Graphics g, RectangleF box, float scale, bool withCat)
    {
        GraphicsState state = g.Save();
        using GraphicsPath frame = CreateRoundedBox(box, 6 * scale);
        g.SetClip(frame, CombineMode.Intersect);
        using SolidBrush skyBrush = new(sky);
        using SolidBrush hillBrush = new(hill);
        g.FillRectangle(skyBrush, box);
        g.FillEllipse(Brushes.White, box.X + (box.Width * 0.12f), box.Y + (box.Height * 0.16f), box.Width * 0.26f, box.Height * 0.16f);
        g.FillEllipse(hillBrush, box.X - (box.Width * 0.3f), box.Y + (box.Height * 0.55f), box.Width * 0.95f, box.Height);
        g.FillEllipse(hillBrush, box.X + (box.Width * 0.35f), box.Y + (box.Height * 0.66f), box.Width, box.Height);
        g.Restore(state);
        if (withCat)
        {
            PointF center = new(box.X + (box.Width * 0.66f), box.Y + (box.Height * 0.56f));
            if (Edition.IsGeneral)
            {
                HousePicture.DrawMascot(g, center, box.Height * 0.5f);
            }
            else
            {
                DrawCatInHouse(g, center, box.Height * 0.5f, eyesOpen: true);
            }
        }
    }

    /// <summary>Points down to something that must be pressed.</summary>
    public static void DrawArrow(Graphics g, PointF tip, float scale)
    {
        using Pen pen = new(Red, 4 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, tip.X, tip.Y - (24 * scale), tip.X, tip.Y);
        g.DrawLines(pen, new[] { new PointF(tip.X - (8 * scale), tip.Y - (8 * scale)), tip, new PointF(tip.X + (8 * scale), tip.Y - (8 * scale)) });
    }

    /// <summary>Green circle with a check, red circle with an exclamation mark, or an empty circle.</summary>
    public static void DrawMark(Graphics g, PointF center, float scale, bool? done)
    {
        float radius = 10 * scale;
        RectangleF circle = new(center.X - radius, center.Y - radius, radius * 2, radius * 2);
        if (done == null)
        {
            using Pen gray = new(Color.FromArgb(200, 192, 176), 2 * scale);
            g.DrawEllipse(gray, circle);
            return;
        }
        using SolidBrush brush = new(done.Value ? Green : Red);
        g.FillEllipse(brush, circle);
        using Pen pen = new(Color.White, 2.6f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        if (done.Value)
        {
            g.DrawLines(pen, new[]
            {
                new PointF(center.X - (4.5f * scale), center.Y + (0.5f * scale)),
                new PointF(center.X - (1.2f * scale), center.Y + (3.8f * scale)),
                new PointF(center.X + (4.8f * scale), center.Y - (3.5f * scale)),
            });
        }
        else
        {
            g.DrawLine(pen, center.X, center.Y - (5 * scale), center.X, center.Y + scale);
            g.FillEllipse(Brushes.White, center.X - (1.5f * scale), center.Y + (3.5f * scale), 3 * scale, 3 * scale);
        }
    }

    /// <summary>Yellow circle with the number of a step.</summary>
    public static void DrawNumber(Graphics g, PointF center, float scale, int number, Font font)
    {
        float radius = 11 * scale;
        RectangleF circle = new(center.X - radius, center.Y - radius, radius * 2, radius * 2);
        using SolidBrush brush = new(Yellow);
        g.FillEllipse(brush, circle);
        TextRenderer.DrawText(g, number.ToString(CultureInfo.InvariantCulture), font, Rectangle.Round(circle), Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    public static GraphicsPath CreateRoundedBox(RectangleF box, float radius)
    {
        float diameter = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        GraphicsPath path = new();
        path.AddArc(box.X, box.Y, diameter, diameter, 180, 90);
        path.AddArc(box.Right - diameter, box.Y, diameter, diameter, 270, 90);
        path.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(box.X, box.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    // Only what the shapes of the icons need: M, L, Q, C and Z with absolute coordinates
    internal static GraphicsPath ParsePath(string data)
    {
        GraphicsPath path = new();
        PointF last = PointF.Empty;
        foreach (Match command in Regex.Matches(data, "([MLQCZ])([^MLQCZ]*)"))
        {
            float[] values = command.Groups[2].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            PointF[] points = Enumerable.Range(0, values.Length / 2).Select(i => new PointF(values[i * 2], values[(i * 2) + 1])).ToArray();
            switch (command.Groups[1].Value)
            {
                case "M":
                    path.StartFigure();
                    break;
                case "L":
                    path.AddLine(last, points[0]);
                    break;
                case "Q":
                    path.AddBezier(last, GetControl(last, points[0]), GetControl(points[1], points[0]), points[1]);
                    break;
                case "C":
                    path.AddBezier(last, points[0], points[1], points[2]);
                    break;
                default:
                    path.CloseFigure();
                    continue;
            }
            last = points[points.Length - 1];
        }
        return path;
    }

    private static PointF GetControl(PointF end, PointF quadratic)
    {
        return new(end.X + ((quadratic.X - end.X) * 2 / 3), end.Y + ((quadratic.Y - end.Y) * 2 / 3));
    }
}
