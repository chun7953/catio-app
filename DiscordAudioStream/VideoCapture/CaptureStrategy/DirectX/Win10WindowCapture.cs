using System.Drawing;

using Composition.WindowsRuntimeHelpers;

using Windows.Graphics.Capture;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

/// <summary>Captures a window without the cat. Only used by the tests.</summary>
public class Win10WindowCapture : CaptureSource
{
    private readonly Win10Capture winCapture;
    private readonly HWND windowHandle;

    public Win10WindowCapture(HWND hWnd, bool captureCursor)
    {
        windowHandle = hWnd;

        GraphicsCaptureItem item = CaptureHelper.CreateItemForWindow(windowHandle);
        winCapture = new(item, captureCursor);
    }

    public override Bitmap? CaptureFrame()
    {
        Bitmap? result = winCapture.CaptureFrame();
        // Check if the window has been closed or it just doesn't have new content
        if (result == null && !PInvoke.IsWindow(windowHandle))
        {
            throw new InvalidOperationException("Window was closed");
        }
        return result;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            winCapture.Dispose();
        }
    }
}
