using System.Diagnostics;

using DiscordAudioStream.VideoCapture;

namespace DiscordAudioStream;

/// <summary>Parts of the report about the picture and the audio that don't change the state of the program.</summary>
internal static class StatusReport
{
    /// <summary>How the last frames were displayed.</summary>
    public static string Picture => FrameStats.LastResult
        + (Properties.Settings.Default.GpuDisplay ? "" : Language.Pick(" (\"Fix a wrong picture\" is on)", "（「映像が乱れるときの対策」がオン）"));

    public static string GetMemory()
    {
        const long MEGABYTE = 1024 * 1024;
        using Process process = Process.GetCurrentProcess();
        return $"{process.PrivateMemorySize64 / MEGABYTE} MB";
    }

    /// <param name="gameProcess">Null if there is no stream.</param>
    /// <param name="catProcesses">Processes of the cat, or of the selected mascot.</param>
    public static string DescribePermissions(uint? gameProcess, IReadOnlyCollection<uint> catProcesses)
    {
        string none = Language.Pick("none", "なし");
        string game = gameProcess is uint id ? Elevation.Describe(id) : none;
        string cat = catProcesses.Count == 0 ? none : string.Join(Language.Pick(" + ", "と"), catProcesses.Select(Elevation.Describe));
        using Process current = Process.GetCurrentProcess();
        string own = Elevation.Describe((uint)current.Id);
        return Language.Pick($"game {game}, {Companion.Name} {cat}, Catio {own}", $"ゲーム {game}、{Companion.Name} {cat}、Catio {own}");
    }
}
