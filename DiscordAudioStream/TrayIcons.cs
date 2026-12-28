using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiscordAudioStream;

/// <summary>
/// Variants of the icon, so that the state can be seen without opening the menu. The cat sleeps until there is a stream,
/// and then it opens its eyes. The picture of the house is pale until then.
/// </summary>
internal sealed class TrayIcons : IDisposable
{
    public enum State
    {
        /// <summary>Nothing will be streamed until the user does something.</summary>
        Stopped,
        Waiting,
        Streaming,
        Problem,
    }

    private static readonly Color problemColor = Color.FromArgb(0xE5, 0x1C, 0x23);

    private readonly Dictionary<State, Icon> icons = new();

    public TrayIcons(Icon icon)
    {
        using Icon small = new(icon, SystemInformation.SmallIconSize);
        int size = SystemInformation.SmallIconSize.Width;
        using Bitmap normal = HousePicture.IsUsed ? HousePicture.Create(size, streaming: true) : small.ToBitmap();
        using Bitmap asleep = HousePicture.IsUsed ? HousePicture.Create(size, streaming: false) : LoadAsleep();
        icons[State.Waiting] = ToIcon(asleep);
        icons[State.Stopped] = CreateIcon(asleep, DrawWithoutColor);
        icons[State.Streaming] = ToIcon(normal);
        icons[State.Problem] = CreateIcon(normal, g => DrawWarning(g, normal.Size));

        void DrawWithoutColor(Graphics g)
        {
            const float RED = 0.3f;
            const float GREEN = 0.59f;
            const float BLUE = 0.11f;
            const float OPACITY = 0.6f;
            ColorMatrix gray = new(new[]
            {
                new[] { RED, RED, RED, 0, 0 },
                new[] { GREEN, GREEN, GREEN, 0, 0 },
                new[] { BLUE, BLUE, BLUE, 0, 0 },
                new[] { 0, 0, 0, OPACITY, 0 },
                new float[] { 0, 0, 0, 0, 1 },
            });
            using ImageAttributes attributes = new();
            attributes.SetColorMatrix(gray);
            g.Clear(Color.Transparent);
            g.DrawImage(asleep, new Rectangle(Point.Empty, asleep.Size), 0, 0, asleep.Width, asleep.Height, GraphicsUnit.Pixel, attributes);
        }
    }

    public Icon Get(State state)
    {
        return icons[state];
    }

    public void Dispose()
    {
        foreach (Icon icon in icons.Values)
        {
            // Icon.FromHandle doesn't own the handle
            _ = PInvoke.DestroyIcon((HICON)icon.Handle);
            icon.Dispose();
        }
        icons.Clear();
    }

    private static Bitmap LoadAsleep()
    {
        using Stream stream = typeof(TrayIcons).Assembly.GetManifestResourceStream("Tray.asleep.ico");
        using Icon icon = new(stream, SystemInformation.SmallIconSize);
        return icon.ToBitmap();
    }

    private static Icon CreateIcon(Bitmap normal, Action<Graphics> draw)
    {
        using Bitmap bitmap = new(normal);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            draw(g);
        }
        return ToIcon(bitmap);
    }

    private static Icon ToIcon(Bitmap bitmap)
    {
        return Icon.FromHandle(bitmap.GetHicon());
    }

    private static void DrawWarning(Graphics g, Size size)
    {
        // With 16 pixels, a smaller one can't be distinguished
        float diameter = size.Width * 0.6f;
        float border = Math.Max(1, size.Width / 16f);
        RectangleF dot = new(size.Width - diameter, size.Height - diameter, diameter - 0.5f, diameter - 0.5f);
        using SolidBrush white = new(Color.White);
        using SolidBrush brush = new(problemColor);
        g.FillEllipse(white, dot);
        dot.Inflate(-border, -border);
        g.FillEllipse(brush, dot);
        float width = Math.Max(1.5f, dot.Width * 0.22f);
        float x = dot.X + ((dot.Width - width) / 2);
        g.FillRectangle(white, x, dot.Y + (dot.Height * 0.15f), width, dot.Height * 0.4f);
        g.FillRectangle(white, x, dot.Y + (dot.Height * 0.68f), width, dot.Height * 0.18f);
    }
}
