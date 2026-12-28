using System.Windows.Forms;

using DiscordAudioStream.AudioCapture;
using DiscordAudioStream.VideoCapture;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>
/// Windows and audio devices that are displayed in the menu. Asking Windows for them is slow, so it must be done in
/// a background thread. Otherwise, the menu takes a long time to open.
/// </summary>
internal sealed class MenuLists
{
    public sealed record GameWindow(HWND Handle, string Title, string Filename);
    public sealed record AudioDevice(string Id, string Name);

    // Ignore splash screens and other small windows
    public const int MIN_WIDTH = 400;
    public const int MIN_HEIGHT = 300;

    public IReadOnlyList<GameWindow> Windows { get; private init; } = Array.Empty<GameWindow>();
    public IReadOnlyList<AudioDevice> AudioDevices { get; private init; } = Array.Empty<AudioDevice>();

    /// <summary>Always empty if the mascot can't be selected.</summary>
    public IReadOnlyList<CompanionList.Program> Companions { get; private init; } = Array.Empty<CompanionList.Program>();

    public static MenuLists Load()
    {
        return new() { Windows = GetWindows().ToList(), AudioDevices = GetAudioDevices(), Companions = Edition.IsGeneral ? CompanionList.Find() : Array.Empty<CompanionList.Program>() };
    }

    public bool HasSameItems(MenuLists other)
    {
        return Windows.SequenceEqual(other.Windows) && AudioDevices.SequenceEqual(other.AudioDevices) && Companions.SequenceEqual(other.Companions);
    }

    public static IEnumerable<GameWindow> GetWindows()
    {
        foreach ((HWND handle, string title, string filename) in WindowList.GetAll())
        {
            bool ignored = Companion.IsProgram(filename)
                || filename.Equals(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            // The size of a minimized window is unknown
            if (!ignored && (PInvoke.IsIconic(handle)
                || (PInvoke.GetClientRect(handle, out RECT size) && size.Width >= MIN_WIDTH && size.Height >= MIN_HEIGHT)))
            {
                yield return new(handle, title, filename);
            }
        }
    }

    private static IReadOnlyList<AudioDevice> GetAudioDevices()
    {
        try
        {
            AudioOutput.CheckProblem();
            return AudioOutput.GetDevices().Select(d => new AudioDevice(d.Id, d.Name)).ToList();
        }
        catch (System.Runtime.InteropServices.COMException e)
        {
            Logger.Log("Failed to list the audio devices:");
            Logger.Log(e);
            return Array.Empty<AudioDevice>();
        }
    }
}
