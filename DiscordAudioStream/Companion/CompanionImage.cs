using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>
/// The icon of the selected mascot. It is read from the program of the user every time, and never saved or distributed.
/// </summary>
internal static class CompanionImage
{
    private const int SIZE = 256;
    private const int WM_GETICON = 0x7F;
    private const int ICON_BIG = 1;
    private const int GCLP_HICON = -14;
    private const int SMTO_ABORTIFHUNG = 2;
    private const int TIMEOUT_MS = 300;
    private const int BITMAP_HEADER_SIZE = 40;
    private const int ALPHA = unchecked((int)0xFF000000);

    /// <summary>Must be used from the UI thread. Null if nothing is selected, or if it has no icon.</summary>
    public static Bitmap? Current { get; private set; }

    /// <summary>Replaces the current one.</summary>
    public static void Set(Bitmap? image)
    {
        Bitmap? old = Current;
        Current = image;
        old?.Dispose();
    }

    /// <summary>Don't call it from the UI thread, the other program may not answer.</summary>
    public static Bitmap? Load()
    {
        if (!Companion.IsSelected)
        {
            return null;
        }
        try
        {
            // The icon of Java or Python doesn't tell anything
            return Companion.IsSharedHost
                ? LoadFromWindow() ?? LoadFromFile(Companion.FindFile())
                : LoadFromFile(Companion.FindFile()) ?? LoadFromWindow();
        }
        catch (Exception e)
        {
            Logger.Log("Failed to read the icon of the mascot:");
            Logger.Log(e);
            return null;
        }
    }

    private static Bitmap? LoadFromFile(string? file)
    {
        if (file == null)
        {
            return null;
        }
        IntPtr[] icons = new IntPtr[1];
        uint count = PrivateExtractIconsW(file, 0, SIZE, SIZE, icons, null, 1, 0);
        if (count is 0 or uint.MaxValue || icons[0] == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return ToBitmap(icons[0]);
        }
        finally
        {
            _ = PInvoke.DestroyIcon((Windows.Win32.UI.WindowsAndMessaging.HICON)icons[0]);
        }
    }

    // These icons belong to the other program, so they must not be destroyed
    private static Bitmap? LoadFromWindow()
    {
        HashSet<uint> processes = Companion.FindProcesses();
        Bitmap? result = null;
        _ = PInvoke.EnumWindows(
            (window, parameter) =>
            {
                if (!processes.Contains(WindowGeometry.GetProcessId(window)))
                {
                    return true;
                }
                _ = SendMessageTimeoutW(window, WM_GETICON, (IntPtr)ICON_BIG, IntPtr.Zero, SMTO_ABORTIFHUNG, TIMEOUT_MS, out IntPtr icon);
                if (icon == IntPtr.Zero)
                {
                    icon = GetClassLongPtrW(window, GCLP_HICON);
                }
                if (icon != IntPtr.Zero)
                {
                    result = ToBitmap(icon);
                }
                return result == null;
            },
            IntPtr.Zero
        );
        return result;
    }

    // Icon.ToBitmap may lose the transparency of icons that aren't loaded by .NET
    private static Bitmap? ToBitmap(IntPtr handle)
    {
        if (!GetIconInfo(handle, out IconInfo info))
        {
            return null;
        }
        try
        {
            if (info.Color == IntPtr.Zero)
            {
                // Black and white, these are only cursors and very old programs
                using Icon icon = Icon.FromHandle(handle);
                return icon.ToBitmap();
            }
            using Bitmap size = Image.FromHbitmap(info.Color);
            int[] colors = ReadPixels(info.Color, size.Size);
            if (colors.All(c => (c & ALPHA) == 0))
            {
                // Icons with few colors have the transparency in another image, where white is transparent
                int[] mask = ReadPixels(info.Mask, size.Size);
                colors = colors.Select((c, i) => (mask[i] & ~ALPHA) == 0 ? c | ALPHA : 0).ToArray();
            }
            Bitmap result = new(size.Width, size.Height, PixelFormat.Format32bppArgb);
            BitmapData data = result.LockBits(new Rectangle(Point.Empty, result.Size), ImageLockMode.WriteOnly, result.PixelFormat);
            Marshal.Copy(colors, 0, data.Scan0, colors.Length);
            result.UnlockBits(data);
            return result;
        }
        finally
        {
            _ = DeleteObject(info.Color);
            _ = DeleteObject(info.Mask);
        }
    }

    private static int[] ReadPixels(IntPtr bitmap, Size size)
    {
        int[] pixels = new int[size.Width * size.Height];
        // A negative height means that the first row is the top one
        BitmapHeader header = new() { Size = BITMAP_HEADER_SIZE, Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32 };
        using Graphics screen = Graphics.FromHwnd(IntPtr.Zero);
        IntPtr context = screen.GetHdc();
        try
        {
            return GetDIBits(context, bitmap, 0, (uint)size.Height, pixels, ref header, 0) == 0
                ? throw new InvalidOperationException("The pixels of the icon can't be read")
                : pixels;
        }
        finally
        {
            screen.ReleaseHdc(context);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int ImageSize;
        public int PixelsPerMeterX;
        public int PixelsPerMeterY;
        public int UsedColors;
        public int ImportantColors;
        // Windows writes the masks here in some formats
        public int Reserved1;
        public int Reserved2;
        public int Reserved3;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetDIBits(IntPtr context, IntPtr bitmap, uint start, uint lines, [Out] int[] pixels, ref BitmapHeader header, uint usage);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, [Out] IntPtr[] icons, [Out] uint[]? ids, uint count, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr window, int message, IntPtr wParam, IntPtr lParam, int flags, int timeout, out IntPtr result);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetClassLongPtrW(IntPtr window, int index);
}
