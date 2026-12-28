using System.Drawing;
using System.Drawing.Imaging;

using Composition.WindowsRuntimeHelpers;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

/// <summary>A transparent window that is captured and drawn over the game.</summary>
internal sealed class OverlayWindow : IDisposable
{
    // Small windows are captured completely, because they may enter the game without being painted again
    private const int MAX_COMPLETE_AREA = 1024 * 1024;
    // Part of the image that must be transparent. A normal window may have round corners or a shadow
    private const float MIN_TRANSPARENT = 0.05f;

    private readonly GpuPainter? painter;
    private readonly Win10Capture capture;
    private bool transparencyChecked;
    private double scale = 1;
    private Rectangle windowArea;
    private Rectangle capturedArea;
    private CapturedImage? image;
    private Rectangle imageArea;
    private Point overlayLocation;
    private Point imageOverlayLocation;

    public OverlayWindow(HWND handle, GpuPainter? painter)
    {
        Handle = handle;
        this.painter = painter;
        Logger.Log($"Capturing cat window {handle}: {WindowGeometry.GetFrameBounds(handle)}");
        // The window of the cat may be as large as all the screens, so each image needs a lot of memory
        capture = new(CaptureHelper.CreateItemForWindow(handle), captureCursor: false, frames: 2)
        {
            // Windows.Graphics.Capture uses premultiplied alpha
            BitmapFormat = PixelFormat.Format32bppPArgb,
            CustomAreaCrop = GetCrop,
            CustomScaleFactor = () => scale,
        };
    }

    public HWND Handle { get; }

    /// <returns>Whether the image has changed since the last call. Null if the window isn't transparent.</returns>
    public bool? Update(Rectangle newWindowArea, double newScale)
    {
        windowArea = newWindowArea;
        scale = newScale;
        CapturedImage? newImage = capture.CaptureImage(painter);
        if (newImage == null)
        {
            return FollowOverlay();
        }
        if (!transparencyChecked && !HasTransparency(newImage))
        {
            newImage.Dispose();
            return null;
        }
        transparencyChecked = true;
        image?.Dispose();
        image = newImage;
        imageArea = capturedArea;
        imageOverlayLocation = overlayLocation;
        return true;
    }

    public void Draw(Bitmap frame, Rectangle area)
    {
        if (image?.Bitmap != null)
        {
            using Graphics g = Graphics.FromImage(frame);
            g.DrawImage(image.Bitmap, GetPosition(image, area));
        }
    }

    public void Draw(SharpDX.Direct3D11.RenderTargetView target, Size targetSize, Rectangle area)
    {
        if (image?.Texture != null)
        {
            painter?.Draw(image.Texture, image.TextureArea, target, targetSize, GetPosition(image, area), transparent: true);
        }
    }

    public void Dispose()
    {
        capture.Dispose();
        image?.Dispose();
        image = null;
    }

    private Rectangle GetPosition(CapturedImage cat, Rectangle area)
    {
        int x = (int)Math.Round((imageArea.X - area.X) * scale);
        int y = (int)Math.Round((imageArea.Y - area.Y) * scale);
        return new Rectangle(new Point(x, y), cat.Size);
    }

    private static bool IsCapturedCompletely(Rectangle overlay)
    {
        return Edition.IsGeneral && (long)overlay.Width * overlay.Height <= MAX_COMPLETE_AREA;
    }

    // The overlay may have been moved without generating a new frame
    private bool FollowOverlay()
    {
        if (image == null)
        {
            return false;
        }
        Rectangle overlay = WindowGeometry.GetFrameBounds(Handle);
        if ((!overlay.IntersectsWith(windowArea) && !IsCapturedCompletely(overlay)) || !PInvoke.IsWindowVisible(Handle))
        {
            image.Dispose();
            image = null;
            return true;
        }
        if (overlay.Location == imageOverlayLocation)
        {
            return false;
        }
        imageArea.Offset(overlay.X - imageOverlayLocation.X, overlay.Y - imageOverlayLocation.Y);
        imageOverlayLocation = overlay.Location;
        return true;
    }

    // The window may be as large as the screen. Only capture the part that is over the streamed window
    private Rectangle GetCrop()
    {
        Rectangle overlay = WindowGeometry.GetFrameBounds(Handle);
        overlayLocation = overlay.Location;
        capturedArea = IsCapturedCompletely(overlay) ? overlay : Rectangle.Intersect(overlay, windowArea);
        Rectangle crop = capturedArea;
        crop.Offset(-overlay.X, -overlay.Y);
        return crop;
    }

    private bool HasTransparency(CapturedImage image)
    {
        if (image.Bitmap != null)
        {
            return HasTransparency(image.Bitmap);
        }
        Rectangle everything = new(Point.Empty, image.Size);
        using Bitmap bitmap = capture.DrawToBitmap(image.Size, target =>
            painter!.Draw(image.Texture!, image.TextureArea, target, image.Size, everything, transparent: false));
        return HasTransparency(bitmap);
    }

    private static unsafe bool HasTransparency(Bitmap bitmap)
    {
        const int SAMPLES = 32;
        Rectangle bounds = new(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            int transparent = 0;
            for (int i = 0; i < SAMPLES * SAMPLES; i++)
            {
                int x = i % SAMPLES * bitmap.Width / SAMPLES;
                int y = i / SAMPLES * bitmap.Height / SAMPLES;
                byte alpha = ((byte*)data.Scan0)[y * data.Stride + x * 4 + 3];
                transparent += alpha < byte.MaxValue ? 1 : 0;
            }
            return Edition.IsGeneral ? transparent >= SAMPLES * SAMPLES * MIN_TRANSPARENT : transparent > 0;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
