using System.Diagnostics;
using System.Drawing;

using Composition.WindowsRuntimeHelpers;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

/// <summary>
/// Captures a window and draws the cat, or the selected mascot, on top of it.
/// Both windows are captured separately, so any other window that covers the captured one is never streamed.
/// </summary>
public class WindowWithCatCapture : CaptureSource
{
    // Must be lower than the time that DrawThread waits before displaying a warning
    private const int REPEAT_FRAME_AFTER_MS = 1000;

    // The frames that are captured while a window is being resized may be incomplete or displaced
    private const int RESIZE_ANIMATION_MS = 300;
    private const int RESTART_AFTER_RESIZE_MS = 600;

    private readonly HWND windowHandle;
    private readonly bool captureCursor;
    private Win10Capture windowCapture;
    private readonly CatOverlay cat = new();
    private readonly Stopwatch timeSinceLastFrame = Stopwatch.StartNew();
    private readonly Stopwatch timeSinceResize = new();
    private Size lastClientSize;

    private Rectangle capturedArea;
    private GpuPainter? painter;
    private CapturedImage? windowFrame;
    private bool catWasVisible;
    private volatile bool repeatFrame;

    /// <summary>When Windows displayed the last frame. Null if only the cat has changed since the previous one.</summary>
    internal double? NewFrameTime { get; private set; }

    /// <summary>Display the last frame again, even if it has not changed. Can be called from any thread.</summary>
    internal void RepeatFrame()
    {
        repeatFrame = true;
    }

    internal HWND WindowHandle => windowHandle;

    public WindowWithCatCapture(HWND hWnd, bool captureCursor)
    {
        windowHandle = hWnd;
        this.captureCursor = captureCursor;
        windowCapture = StartCapture();
    }

    private Win10Capture StartCapture()
    {
        return new(CaptureHelper.CreateItemForWindow(windowHandle), captureCursor, onlyRecentFrames: true) { CustomAreaCrop = GetCrop };
    }

    // Games always draw another frame after being resized. If the window doesn't, start a new capture to get one
    private void RefreshAfterResize(bool hasNewFrame)
    {
        Size clientSize = WindowGeometry.GetClientArea(windowHandle).Size;
        if (clientSize != lastClientSize || (windowCapture.WaitingForCompleteFrame && !timeSinceResize.IsRunning))
        {
            lastClientSize = clientSize;
            timeSinceResize.Restart();
        }
        if (hasNewFrame && timeSinceResize.ElapsedMilliseconds > RESIZE_ANIMATION_MS)
        {
            timeSinceResize.Reset();
        }
        else if (timeSinceResize.ElapsedMilliseconds > RESTART_AFTER_RESIZE_MS)
        {
            timeSinceResize.Reset();
            windowCapture.Dispose();
            windowCapture = StartCapture();
        }
    }

    public override Bitmap? CaptureFrame()
    {
        SetPainter(null);
        if (!Update(out Rectangle area) || windowFrame?.Bitmap == null)
        {
            return null;
        }
        Bitmap result = new(windowFrame.Bitmap);
        if (catWasVisible)
        {
            cat.Draw(result, area);
        }
        result.Tag = NewFrameTime;
        return result;
    }

    /// <summary>Captures a frame and displays it, everything in the video memory.</summary>
    /// <returns>Size of the frame. Null if there is nothing new.</returns>
    internal Size? RenderFrame(GpuPainter newPainter, Func<Size, GpuWindowOutput> getOutput)
    {
        SetPainter(newPainter);
        if (!Update(out Rectangle area) || windowFrame?.Texture == null)
        {
            return null;
        }
        GpuWindowOutput output = getOutput(windowFrame.Size);
        Compose(newPainter, output.Begin(windowFrame.Size), area);
        output.Show();
        return windowFrame.Size;
    }

    /// <summary>Only for tests: same as RenderFrame, but returns the result.</summary>
    internal Bitmap? RenderToBitmap(GpuPainter newPainter)
    {
        SetPainter(newPainter);
        if (!Update(out Rectangle area) || windowFrame?.Texture == null)
        {
            return null;
        }
        return windowCapture.DrawToBitmap(windowFrame.Size, target => Compose(newPainter, target, area));
    }

    // This must be the only operation for each frame, in order to use the graphics card as little as possible
    private void Compose(GpuPainter gpuPainter, SharpDX.Direct3D11.RenderTargetView target, Rectangle area)
    {
        Size size = windowFrame!.Size;
        Rectangle everything = new(Point.Empty, size);
        gpuPainter.Draw(windowFrame.Texture!, windowFrame.TextureArea, target, size, everything, transparent: false);
        if (catWasVisible)
        {
            cat.Draw(target, size, area);
        }
    }

    private void SetPainter(GpuPainter? newPainter)
    {
        if (newPainter == painter)
        {
            return;
        }
        painter = newPainter;
        Restart();
    }

    /// <summary>Captures everything again. The last frame can't be used anymore, a new capture always provides another one.</summary>
    internal void Restart()
    {
        windowFrame?.Dispose();
        windowFrame = null;
        windowCapture.Dispose();
        windowCapture = StartCapture();
        cat.SetPainter(painter);
    }

    /// <returns>False if there is nothing new to display.</returns>
    private bool Update(out Rectangle area)
    {
        area = Rectangle.Empty;
        if (!PInvoke.IsWindow(windowHandle))
        {
            throw new InvalidOperationException("Window was closed");
        }

        CapturedImage? newFrame = windowCapture.CaptureImage(painter);
        if (PInvoke.IsIconic(windowHandle))
        {
            newFrame?.Dispose();
            return false;
        }
        RefreshAfterResize(newFrame != null);

        bool changed = newFrame != null;
        NewFrameTime = changed ? windowCapture.LastFrameTime : null;
        if (newFrame != null)
        {
            windowFrame?.Dispose();
            windowFrame = newFrame;
        }
        if (windowFrame == null)
        {
            return false;
        }

        // The window may have been moved without generating a new frame
        area = new(WindowGeometry.GetClientArea(windowHandle).Location, capturedArea.Size);
        bool catVisible = WindowGeometry.IsVisibleAtCursor(windowHandle, area);
        if (catVisible)
        {
            changed |= cat.Update(area, (double)windowFrame.Size.Width / area.Width);
        }
        changed |= catVisible != catWasVisible;
        catWasVisible = catVisible;

        if (repeatFrame)
        {
            repeatFrame = false;
            changed = true;
        }
        if (!changed && timeSinceLastFrame.ElapsedMilliseconds < REPEAT_FRAME_AFTER_MS)
        {
            return false;
        }
        timeSinceLastFrame.Restart();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            windowCapture.Dispose();
            windowFrame?.Dispose();
            cat.Dispose();
        }
    }

    // Area of the captured texture that has to be streamed: omit the title bar and the borders
    private Rectangle GetCrop()
    {
        Rectangle client = WindowGeometry.GetClientArea(windowHandle);
        Rectangle frame = WindowGeometry.GetCapturedBounds(windowHandle, windowCapture.ContentSize);
        Rectangle visible = Rectangle.Intersect(client, frame);
        if (!visible.IsEmpty)
        {
            capturedArea = visible;
        }
        visible.Offset(-frame.X, -frame.Y);
        return visible;
    }
}

internal static class WindowGeometry
{
    /// <summary>Client area, in screen coordinates.</summary>
    public static Rectangle GetClientArea(HWND hWnd)
    {
        Point location = Point.Empty;
        if (!PInvoke.GetClientRect(hWnd, out RECT rect) || !PInvoke.ClientToScreen(hWnd, ref location))
        {
            throw new InvalidOperationException("Window was closed");
        }
        // Maximized windows may be slightly larger than the part that is displayed (and captured)
        Rectangle client = new(location, new Size(rect.Width, rect.Height));
        Rectangle visible = Rectangle.Intersect(client, GetFrameBounds(hWnd));
        return visible.IsEmpty ? client : visible;
    }

    /// <summary>Size of the stream of this window. Empty if the window is minimized or closed.</summary>
    public static Size GetStreamSize(HWND hWnd)
    {
        try
        {
            Size client = PInvoke.IsIconic(hWnd) ? Size.Empty : GetClientArea(hWnd).Size;
            Size size = client.IsEmpty ? Size.Empty : client.Scale(CaptureResizer.GetScaleFactor(client));
            return size.Width == 0 || size.Height == 0 ? Size.Empty : size;
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            return Size.Empty;
        }
    }

    /// <summary>
    /// Area that is captured by Windows.Graphics.Capture, in screen coordinates.
    /// It is usually the visible frame, but maximized windows may include the borders that are outside of the screen.
    /// </summary>
    public static Rectangle GetCapturedBounds(HWND hWnd, Size contentSize)
    {
        Rectangle frame = GetFrameBounds(hWnd);
        if (contentSize != frame.Size && PInvoke.GetWindowRect(hWnd, out RECT rect))
        {
            Rectangle window = Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);
            if (contentSize == window.Size)
            {
                return window;
            }
        }
        return frame;
    }

    /// <summary>Visible part of the window, in screen coordinates.</summary>
    public static Rectangle GetFrameBounds(HWND hWnd)
    {
        PInvoke.DwmGetWindowAttribute(hWnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame)
            .AssertSuccess("Failed to get window frame");
        return Rectangle.FromLTRB(frame.left, frame.top, frame.right, frame.bottom);
    }

    /// <summary>
    /// Whether the user can see this window at the position of the cursor. It does not need to be the active window.
    /// </summary>
    public static bool IsVisibleAtCursor(HWND hWnd, Rectangle area)
    {
        if (!PInvoke.GetCursorPos(out Point cursor) || !area.Contains(cursor))
        {
            return false;
        }
        // Click-through windows (such as the cat) are ignored by WindowFromPoint
        HWND topWindow = PInvoke.WindowFromPoint(cursor);
        if (topWindow.IsNull)
        {
            return false;
        }
        uint topProcess = GetProcessId(topWindow);
        return topProcess == GetProcessId(hWnd) || CatOverlay.IsCatProcess(topProcess);
    }

    public static uint GetProcessId(HWND hWnd)
    {
        _ = PInvoke.GetWindowThreadProcessId(hWnd, out uint processId);
        return processId;
    }
}
