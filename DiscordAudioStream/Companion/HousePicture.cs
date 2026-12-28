using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DiscordAudioStream;

/// <summary>
/// Icon with a yellow house. The mark of Catio is in front of it: a letter C with ears and a tail. The general edition
/// replaces the mark with the selected mascot, and the usual one replaces everything with its own cat when it finds
/// The usual mascot. The mark and the mascot are pale until there is a stream, instead of a cat that opens its eyes.
/// </summary>
internal static class HousePicture
{
    private const float ICON_SIZE = 32;
    private const float PALE = 0.4f;
    // Area for the mascot, in the lower part because of the roof
    private const float MASCOT_SIZE = 22;
    private const float MASCOT_CENTER_Y = 18.8f;

    // The mark is drawn in a square with this size. The first shape is a line, the second one is filled
    private const int MARK_SIZE = 256;
    private const float MARK_UNITS = 104;
    private const string LETTER_AND_TAIL = "M66 38 C60 31 53 29 47 29 C31 29 20 41 20 56 C20 71 31 83 47 83 C72 86 87 79 87 62 C87 54 91 50 97 49";
    private const string EARS = "M20 37 L18 11 L38 24 Z M50 23 L68 12 L68 34 Z";
    private const float LETTER_WIDTH = 15;
    private const float EARS_WIDTH = 4;
    private const float BORDER = 10;

    /// <summary>Whether the usual mascot is running. Only used in its edition. Must be used from the UI thread.</summary>
    public static bool IsCatConnected { get; set; }

    /// <summary>If not, the icon is the cat that opens and closes its eyes.</summary>
    public static bool IsUsed => Edition.IsGeneral || !IsCatConnected;

    public static Bitmap Create(int size, bool streaming)
    {
        Bitmap bitmap = new(size, size, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Draw(g, new(size / 2f, size / 2f), size, streaming);
        return bitmap;
    }

    public static void Draw(Graphics g, PointF center, float size, bool streaming)
    {
        GraphicsState state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TranslateTransform(center.X - (size / 2), center.Y - (size / 2));
        g.ScaleTransform(size / ICON_SIZE, size / ICON_SIZE);
        using (GraphicsPath house = GuideArt.CreateHouse())
        using (SolidBrush brush = new(GuideArt.Yellow))
        {
            g.FillPath(brush, house);
        }
        DrawMascot(g, new(ICON_SIZE / 2, MASCOT_CENTER_Y), MASCOT_SIZE, streaming ? 1 : PALE);
        g.Restore(state);
    }

    /// <summary>The mascot without the house. If there is none, it is the mark of Catio.</summary>
    public static void DrawMascot(Graphics g, PointF center, float size, float opacity = 1)
    {
        Bitmap image = CompanionImage.Current ?? mark.Value;
        float zoom = size / Math.Max(image.Width, image.Height);
        PointF corner = new(center.X - (image.Width * zoom / 2), center.Y - (image.Height * zoom / 2));
        PointF[] corners = { corner, new(corner.X + (image.Width * zoom), corner.Y), new(corner.X, corner.Y + (image.Height * zoom)) };
        ColorMatrix colors = new() { Matrix33 = opacity };
        using ImageAttributes attributes = new();
        attributes.SetColorMatrix(colors);
        // Without this, the border is mixed with the outside of the image
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(image, corners, new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel, attributes);
    }

    // It is needed until the program is closed
    private static readonly Lazy<Bitmap> mark = new(() =>
    {
        Bitmap bitmap = new(MARK_SIZE, MARK_SIZE, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(MARK_SIZE / MARK_UNITS, MARK_SIZE / MARK_UNITS);
        // With the border, they are 7 to 110 units from the left, and 4 to 97 from the top
        g.TranslateTransform(-6.5f, 1.5f);
        DrawMark(g, Color.White, BORDER);
        DrawMark(g, GuideArt.Black, 0);
        return bitmap;
    });

    private static void DrawMark(Graphics g, Color color, float border)
    {
        using GraphicsPath letter = GuideArt.ParsePath(LETTER_AND_TAIL);
        using GraphicsPath ears = GuideArt.ParsePath(EARS);
        using SolidBrush brush = new(color);
        using Pen letterPen = new(color, LETTER_WIDTH + border) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using Pen earsPen = new(color, EARS_WIDTH + border) { LineJoin = LineJoin.Round };
        g.DrawPath(letterPen, letter);
        g.FillPath(brush, ears);
        g.DrawPath(earsPen, ears);
    }
}
