using System.Diagnostics;

using DiscordAudioStream.VideoCapture;

namespace DiscordAudioStream;

/// <summary>
/// Finds the selected mascot when an update has changed the name of its file. Only used while there is no program with the
/// old name.
/// </summary>
internal static class CompanionSuccessor
{
    public sealed record Successor(string OldFile, string File, string Name);

    // The mascot is searched several times per second, from several threads
    private const int SEARCH_INTERVAL_MS = 2000;

    private static readonly object searchLock = new();
    private static readonly Stopwatch timeSinceSearch = new();
    // Reading the name of a program uses the disk
    private static readonly Dictionary<uint, (string File, string Name)> knownPrograms = new();
    private static HashSet<uint> lastResult = new();
    private static string lastFile = "";
    private static volatile Successor? found;

    /// <summary>The last one that was found, if it replaces this file.</summary>
    public static Successor? GetFound(string oldFile)
    {
        return found is Successor successor && successor.OldFile == oldFile ? successor : null;
    }

    /// <summary>The user may select the old one again later.</summary>
    public static void Forget()
    {
        found = null;
    }

    public static HashSet<uint> FindProcesses(string oldFile, string oldName)
    {
        lock (searchLock)
        {
            if (oldFile != lastFile || !timeSinceSearch.IsRunning || timeSinceSearch.ElapsedMilliseconds >= SEARCH_INTERVAL_MS)
            {
                lastResult = Search(oldFile, oldName);
                lastFile = oldFile;
                timeSinceSearch.Restart();
            }
            return new(lastResult);
        }
    }

    private static HashSet<uint> Search(string oldFile, string oldName)
    {
        // Other windows are ignored, because taking over the wrong program would be worse than finding none
        HashSet<uint> overlays = CompanionList.FindOverlayProcesses();
        foreach (uint closed in knownPrograms.Keys.Where(id => !overlays.Contains(id)).ToList())
        {
            _ = knownPrograms.Remove(closed);
        }
        HashSet<uint> result = new();
        string? newFile = null;
        foreach (uint id in overlays)
        {
            if (!knownPrograms.TryGetValue(id, out (string File, string Name) program))
            {
                string file = WindowList.GetProcessFilename(id, "");
                program = (file, CompanionList.CanBeSelected(file) ? Companion.GetName(file, "") : "");
                knownPrograms[id] = program;
            }
            if (program.Name.Length == 0 || Companion.IsSharedHostFile(program.File) || CompanionNames.IsInstaller(program.File, program.Name)
                || !CompanionNames.AreSameProduct(oldFile, oldName, program.File, program.Name))
            {
                continue;
            }
            // Two versions may be running
            newFile ??= program.File;
            if (program.File.Equals(newFile, StringComparison.OrdinalIgnoreCase))
            {
                _ = result.Add(id);
                if (found?.File != program.File || found.OldFile != oldFile)
                {
                    Logger.Log($"The mascot {oldFile} is now {program.File}");
                }
                found = new(oldFile, program.File, program.Name);
            }
        }
        return result;
    }
}
