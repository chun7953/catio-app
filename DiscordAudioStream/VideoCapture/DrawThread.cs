
using System.Diagnostics;
using System.Drawing;

namespace DiscordAudioStream.VideoCapture;

public class DrawThread
{
    public event Action<Bitmap>? PaintFrame;
    public Func<Bitmap?>? CopyDisplayedFrame { get; set; }

    private readonly VideoCaptureManager captureSource;

    private readonly Stopwatch timeSinceLastFrame = new();
    private const int WAIT_FOR_FRAME_MS = 500;
    private const int TIME_TO_MINIMIZED_WARNING_MS = 5000;

    public bool Paused => !timeSinceLastFrame.IsRunning;

    private volatile bool displayedDirectly;

    /// <summary>Called when a frame has been displayed without using this thread.</summary>
    public void FrameDisplayedDirectly()
    {
        displayedDirectly = true;
    }

    public DrawThread(VideoCaptureManager captureSource)
    {
        this.captureSource = captureSource;
    }

    public void Start()
    {
        Thread drawThread = new(DrawThreadRun) { IsBackground = true, Name = "Draw Thread" };
        drawThread.Start();
    }

    private void DrawThreadRun()
    {
        ThreadLoads.Register("Drawing");
        int fps = Properties.Settings.Default.CaptureFramerate;
        Logger.EmptyLine();
        Logger.Log($"Creating Draw thread. Target framerate: {fps} FPS ({captureSource.CaptureIntervalMs} ms)");

        timeSinceLastFrame.Start();

        while (true)
        {
            try
            {
                Bitmap? next = VideoCaptureManager.GetNextFrame();

                // No new data, keep displaying last frame
                if (next == null)
                {
                    NoNewContent();
                    // The capture thread controls the framerate, display each frame as soon as it is ready
                    _ = VideoCaptureManager.WaitForFrame(WAIT_FOR_FRAME_MS);
                    continue;
                }

                PaintFrame?.Invoke(next);
                timeSinceLastFrame.Restart();
            }
            catch (ObjectDisposedException)
            {
                Logger.Log("Form is closing, stop Draw thread.");
                return;
            }
            catch (Exception e)
            {
                // Losing a frame is better than closing the program
                Logger.EmptyLine();
                Logger.Log("Failed to display a frame:");
                Logger.Log(e);
                _ = VideoCaptureManager.WaitForFrame(WAIT_FOR_FRAME_MS);
            }
        }
    }

    private void NoNewContent()
    {
        if (displayedDirectly)
        {
            displayedDirectly = false;
            timeSinceLastFrame.Restart();
            return;
        }
        if (!timeSinceLastFrame.IsRunning || timeSinceLastFrame.ElapsedMilliseconds < TIME_TO_MINIMIZED_WARNING_MS)
        {
            return;
        }

        if (CopyDisplayedFrame != null && !captureSource.Paused)
        {
            Bitmap frame = CopyDisplayedFrame() ?? new Bitmap(1000, 500);
            DrawMinimizedWarning(frame, Language.Pick("Minimized window", "最小化しています"));
            PaintFrame?.Invoke(frame);
        }
        timeSinceLastFrame.Stop();
    }

    private static void DrawMinimizedWarning(Bitmap frame, string waitText)
    {
        using Graphics g = Graphics.FromImage(frame);
        FillBackground(g, Color.FromArgb(150, 0, 0, 0));
        DrawText(g, waitText);
    }

    private static void FillBackground(Graphics g, Color color)
    {
        using Brush darkFade = new SolidBrush(color);
        g.FillRectangle(darkFade, g.VisibleClipBounds);
    }

    private static void DrawText(Graphics g, string text)
    {
        const float SIZE_FACTOR = 0.015f;
        float fontSize = SIZE_FACTOR * g.VisibleClipBounds.Width;
        using Font font = new(SystemFonts.MessageBoxFont.Name, fontSize, FontStyle.Bold);

        SizeF textMeasure = g.MeasureString(text, font);
        float x = (g.VisibleClipBounds.Width - textMeasure.Width) / 2;
        float y = (g.VisibleClipBounds.Height - textMeasure.Height) / 2;

        g.DrawString(text, font, Brushes.White, x, y);
    }
}
