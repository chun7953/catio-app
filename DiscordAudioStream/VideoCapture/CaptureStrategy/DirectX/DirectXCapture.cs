using System.Drawing;
using System.Drawing.Imaging;

using SharpDX;
using SharpDX.Direct3D11;

using Rectangle = System.Drawing.Rectangle;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

public abstract class DirectXCapture : CaptureSource
{
    private readonly Rescaler rescaler;
    protected Device D3DDevice { get; }

    protected DirectXCapture(Device d3dDevice)
    {
        D3DDevice = d3dDevice;
        rescaler = new(d3dDevice);
    }

    public Func<Rectangle>? CustomAreaCrop { get; set; }

    public Func<double>? CustomScaleFactor { get; set; }

    public PixelFormat BitmapFormat { get; init; } = PixelFormat.Format32bppArgb;

    protected Bitmap? ScaledTextureToBitmap(Texture2D originalTexture)
    {
        Rectangle textureArea = new(0, 0, originalTexture.Description.Width, originalTexture.Description.Height);
        // The desktop size may have changed after this frame was captured, never read outside of the texture
        Rectangle area = Rectangle.Intersect(CustomAreaCrop?.Invoke() ?? textureArea, textureArea);
        if (area.Width <= 0 || area.Height <= 0)
        {
            return null;
        }
        double scaleFactor = CustomScaleFactor?.Invoke() ?? CaptureResizer.GetScaleFactor(area.Size);
        if (scaleFactor.Is1())
        {
            return TextureToBitmap(originalTexture, area);
        }
        Rectangle scaledArea = area.Scale(scaleFactor);
        if (scaledArea.Width == 0 || scaledArea.Height == 0)
        {
            return null;
        }
        using Texture2D scaledTexture = rescaler.ScaleTexture(originalTexture, scaleFactor);
        return TextureToBitmap(scaledTexture, scaledArea);
    }

    /// <summary>Same area and size as ScaledTextureToBitmap, but nothing is drawn yet.</summary>
    protected (Rectangle Area, Size Size)? GetScaledArea(Texture2D originalTexture)
    {
        Rectangle textureArea = new(0, 0, originalTexture.Description.Width, originalTexture.Description.Height);
        Rectangle area = Rectangle.Intersect(CustomAreaCrop?.Invoke() ?? textureArea, textureArea);
        if (area.Width <= 0 || area.Height <= 0)
        {
            return null;
        }
        Size size = area.Size.Scale(CustomScaleFactor?.Invoke() ?? CaptureResizer.GetScaleFactor(area.Size));
        return size.Width == 0 || size.Height == 0 ? null : (area, size);
    }

    protected Bitmap ToBitmap(Texture2D texture)
    {
        return TextureToBitmap(texture, new Rectangle(0, 0, texture.Description.Width, texture.Description.Height));
    }

    private Bitmap TextureToBitmap(Texture2D texture, Rectangle copiedArea)
    {
        int width = copiedArea.Width;
        int height = copiedArea.Height;

        using Texture2D screenTexture = CreateReadableTexture(width, height, D3DDevice);
        // Copy resource into memory that can be accessed by the CPU
        ResourceRegion region = new(copiedArea.Left, copiedArea.Top, 0, copiedArea.Right, copiedArea.Bottom, 1);
        D3DDevice.ImmediateContext.CopySubresourceRegion(texture, 0, region, screenTexture, 0);
        DataBox sourceData = D3DDevice.ImmediateContext.MapSubresource(screenTexture, 0, MapMode.Read, MapFlags.None);

        // Create new Bitmap
        Bitmap bmp = new(width, height, BitmapFormat);
        Rectangle boundsRect = new(0, 0, width, height);
        BitmapData destinationData = bmp.LockBits(boundsRect, ImageLockMode.WriteOnly, bmp.PixelFormat);

        nint sourcePtr = sourceData.DataPointer;
        nint destinationPtr = destinationData.Scan0;
        for (int y = 0; y < height; y++)
        {
            // Copy a single line
            Utilities.CopyMemory(destinationPtr, sourcePtr, width * 4);

            // Advance pointers
            sourcePtr += sourceData.RowPitch;
            destinationPtr += destinationData.Stride;
        }

        // Release source and dest locks
        bmp.UnlockBits(destinationData);
        D3DDevice.ImmediateContext.UnmapSubresource(screenTexture, 0);

        return bmp;
    }

    private static Texture2D CreateReadableTexture(int width, int height, Device d3dDevice)
    {
        Texture2DDescription texture2DDescription = new()
        {
            CpuAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None,
            Format = SharpDX.DXGI.Format.B8G8R8A8_UNorm,
            Width = width,
            Height = height,
            OptionFlags = ResourceOptionFlags.None,
            MipLevels = 1,
            ArraySize = 1,
            SampleDescription = { Count = 1, Quality = 0 },
            Usage = ResourceUsage.Staging
        };

        return new Texture2D(d3dDevice, texture2DDescription);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            rescaler.Dispose();
        }
    }
}
