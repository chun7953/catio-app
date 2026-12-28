using Windows.Win32.Foundation;

namespace DiscordAudioStream.VideoCapture;

/// <summary>What has to be captured.</summary>
public class CaptureState
{
    private HWND window = HWND.Null;
    private bool capturingCursor;

    public event Action? StateChanged;

    public HWND WindowHandle
    {
        get => window;
        set
        {
            if (window != value)
            {
                window = value;
                Logger.Log($"Changing the captured window: {value}");
                StateChanged?.Invoke();
            }
        }
    }

    /// <summary>Whether the cursor of Windows is captured too.</summary>
    public bool CapturingCursor
    {
        get => capturingCursor;
        set
        {
            if (capturingCursor != value)
            {
                capturingCursor = value;
                Logger.Log($"Capturing the cursor: {value}");
                StateChanged?.Invoke();
            }
        }
    }
}
