using System.Diagnostics;
using System.Drawing;

using Composition.WindowsRuntimeHelpers;

using SharpDX.Direct3D;
using SharpDX.Direct3D11;

using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

public class Win10Capture : DirectXCapture
{
    private readonly Direct3D11CaptureFramePool framePool;
    private readonly GraphicsCaptureSession session;
    private SizeInt32 lastSize;

    // One frame is being displayed and another one is waiting while the next one arrives
    private const int DEFAULT_FRAMES = 3;
    private readonly int frames;
    private const double RECENT_MS = 9;
    private const int ACTIVE_MS = 100;
    private readonly Stopwatch timeSinceFrame = new();

    /// <summary>Time that can be spent waiting for a recent frame. Depends on the framerate of the stream.</summary>
    internal static volatile int MaxWaitMs = 20;

    /// <summary>Framerate of the stream, for the captures that are created from now on.</summary>
    internal static volatile int StreamFramerate = 30;

    // By default, Windows waits at least 1/60 s between two frames. In a screen of 75 Hz that means every other frame (37.5
    // per second), so a stream of 60 fps would never have enough. It must be shorter than the interval of 60 to 120 Hz
    private static readonly TimeSpan minUpdateInterval = TimeSpan.FromMilliseconds(8);
    private const int DEFAULT_MAX_FRAMERATE = 30;

    /// <summary>Size of the captured item in the last frame.</summary>
    public Size ContentSize => new(lastSize.Width, lastSize.Height);

    /// <summary>The item is now larger and the last frame was incomplete. There may not be another one if the item is static.</summary>
    public bool WaitingForCompleteFrame { get; private set; }

    private static readonly object sharedDeviceLock = new();
    private static Device? sharedDevice;
    // The same device, for Windows.Graphics.Capture
    private static IDirect3DDevice? sharedWinRtDevice;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The other captures use the same device")]
    private readonly IDirect3DDevice device;

    // Frames: images that Windows keeps in the video memory. At least 2, one of them is being displayed
    public Win10Capture(GraphicsCaptureItem item, bool captureCursor, int frames = DEFAULT_FRAMES, bool onlyRecentFrames = false) : base(SharedDevice)
    {
        OnlyRecentFrames = onlyRecentFrames;
        this.frames = frames;
        device = GetWinRtDevice(D3DDevice);
        framePool = Direct3D11CaptureFramePool.Create(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, frames, item.Size);
        session = framePool.CreateCaptureSession(item);

        // Attempt to disable yellow capture border. This method is only available from Windows 11
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
        {
            Logger.Log("Attempting to disable yellow border...");
            DisableBorder(session);
        }

        // Only available from Windows 11 24H2
        if ((OnlyRecentFrames || StreamFramerate > DEFAULT_MAX_FRAMERATE)
            && ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "MinUpdateInterval"))
        {
            SetMinUpdateInterval(session);
        }

        // Control whether the cursor is enabled
        session.IsCursorCaptureEnabled = captureCursor;

        session.StartCapture();
    }

    private static void DisableBorder(GraphicsCaptureSession session)
    {
        // This must be done in a separate method, otherwise a MethodNotFound will be thrown before any code can be executed
        session.IsBorderRequired = false;
    }

    private static void SetMinUpdateInterval(GraphicsCaptureSession session)
    {
        try
        {
            session.MinUpdateInterval = minUpdateInterval;
        }
        catch (Exception e)
        {
            // The stream works without it, only less smoothly
            Logger.Log("Failed to set the interval of the capture:");
            Logger.Log(e);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                session?.Dispose();
            }
            catch (Exception e)
            {
                Logger.Log("Failed to dispose capture session due to exception:");
                Logger.Log(e);
            }
            framePool?.Dispose();
        }
    }

    /// <summary>
    /// When the framerate of the window is higher than the one of the stream, the waiting frame can be old.
    /// Set this to use a recent one, even if it is necessary to wait a bit.
    /// </summary>
    public bool OnlyRecentFrames { get; }

    /// <summary>When Windows displayed the last frame, see FrameStats.Now. Requires OnlyRecentFrames.</summary>
    internal double LastFrameTime { get; private set; }

    /// <summary>
    /// The device that all the captures use. If the graphics driver has been updated or restarted, the previous one never
    /// works again, so this returns another one.
    /// </summary>
    internal static Device SharedDevice
    {
        get
        {
            lock (sharedDeviceLock)
            {
                if (sharedDevice != null && sharedDevice.DeviceRemovedReason.Failure)
                {
                    Logger.Log($"The graphics device was lost ({sharedDevice.DeviceRemovedReason}), creating another one");
                    // Don't dispose it, the old captures still have to be closed
                    sharedDevice = null;
                    sharedWinRtDevice = null;
                }
                return sharedDevice ??= new(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
            }
        }
    }

    private static IDirect3DDevice GetWinRtDevice(Device d3dDevice)
    {
        lock (sharedDeviceLock)
        {
            return d3dDevice == sharedDevice
                ? sharedWinRtDevice ??= Direct3D11Helper.CreateDirect3DDeviceFromSharpDXDevice(d3dDevice)
                : Direct3D11Helper.CreateDirect3DDeviceFromSharpDXDevice(d3dDevice);
        }
    }

    public override Bitmap? CaptureFrame()
    {
        using Direct3D11CaptureFrame? frame = GetFrame();
        using Texture2D? texture = GetTexture(frame);
        return texture == null ? null : ScaledTextureToBitmap(texture);
    }

    /// <param name="painter">If not null, the image stays in the video memory.</param>
    internal CapturedImage? CaptureImage(GpuPainter? painter)
    {
        if (painter == null)
        {
            return CaptureFrame() is Bitmap bitmap ? new(bitmap) : null;
        }
        Direct3D11CaptureFrame? frame = GetFrame();
        Texture2D? texture = GetTexture(frame);
        if (frame == null || texture == null || GetScaledArea(texture) is not (Rectangle area, Size size))
        {
            texture?.Dispose();
            frame?.Dispose();
            return null;
        }
        return new(texture, area, size, frame);
    }

    /// <summary>Draws in the video memory and copies the result to the main memory.</summary>
    internal Bitmap DrawToBitmap(Size size, Action<RenderTargetView> draw)
    {
        using Texture2D texture = new(D3DDevice, new Texture2DDescription()
        {
            Width = size.Width,
            Height = size.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = SharpDX.DXGI.Format.B8G8R8A8_UNorm,
            SampleDescription = new(1, 0),
            BindFlags = BindFlags.RenderTarget,
        });
        using RenderTargetView target = new(D3DDevice, texture);
        D3DDevice.ImmediateContext.ClearRenderTargetView(target, default);
        draw(target);
        return ToBitmap(texture);
    }

    private Direct3D11CaptureFrame? GetFrame()
    {
        Direct3D11CaptureFrame? frame = SkipToLast(null);
        if (!OnlyRecentFrames)
        {
            return frame;
        }
        // If the window is static, don't wait for a frame that will not arrive
        bool active = timeSinceFrame.IsRunning && timeSinceFrame.ElapsedMilliseconds < ACTIVE_MS;
        Stopwatch waiting = Stopwatch.StartNew();
        while (active && waiting.ElapsedMilliseconds < MaxWaitMs && (frame == null || GetAgeMs(frame) > RECENT_MS))
        {
            Thread.Sleep(1);
            frame = SkipToLast(frame);
        }
        if (frame != null)
        {
            timeSinceFrame.Restart();
            LastFrameTime = frame.SystemRelativeTime.TotalMilliseconds;
        }
        return frame;
    }

    private Direct3D11CaptureFrame? SkipToLast(Direct3D11CaptureFrame? frame)
    {
        while (framePool.TryGetNextFrame() is Direct3D11CaptureFrame newer)
        {
            frame?.Dispose();
            frame = newer;
            if (!OnlyRecentFrames)
            {
                break;
            }
        }
        return frame;
    }

    private static double GetAgeMs(Direct3D11CaptureFrame frame)
    {
        return FrameStats.Now - frame.SystemRelativeTime.TotalMilliseconds;
    }

    private Texture2D? GetTexture(Direct3D11CaptureFrame? frame)
    {
        if (frame == null)
        {
            // No new content
            return null;
        }

        int width = frame.ContentSize.Width;
        int height = frame.ContentSize.Height;

        if (width <= 0 || height <= 0)
        {
            // The window is being closed or minimized
            return null;
        }
        if (width != lastSize.Width || height != lastSize.Height)
        {
            lastSize = frame.ContentSize;
            framePool.Recreate(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, frames, frame.ContentSize);
        }

        Texture2D texture = Direct3D11Helper.CreateSharpDXTexture2D(frame.Surface);
        WaitingForCompleteFrame = texture.Description.Width < width || texture.Description.Height < height;
        if (WaitingForCompleteFrame)
        {
            texture.Dispose();
            return null;
        }
        return texture;
    }
}
