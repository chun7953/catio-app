using System.Diagnostics;

using DiscordAudioStream.Properties;

namespace DiscordAudioStream;

/// <summary>The program that is drawn over the game. It is always the usual mascot, unless this is the general edition.</summary>
internal static class Companion
{
    // It depends on the user
    private const string FIXED_PROCESS = "";
    private const string FIXED_NAME = "";

    // They run the programs of others, so the name of the process doesn't tell which one it is
    private static readonly HashSet<string> sharedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "java", "javaw", "python", "pythonw", "electron", "node", "wscript", "mshta", "autohotkey", "autohotkey64", "autohotkeyu64", "love", "godot",
    };

    public static bool IsSelected => !Edition.IsGeneral || Settings.Default.CompanionFile.Length > 0;

    /// <summary>Path of the program. Empty if none is selected, or if it isn't needed.</summary>
    public static string File => Edition.IsGeneral ? Settings.Default.CompanionFile : "";

    public static string ProcessName => Path.GetFileNameWithoutExtension(Edition.IsGeneral ? File : CompanionSuccessor.GetFound(FIXED_PROCESS)?.File ?? FIXED_PROCESS);

    /// <summary>Name for the texts.</summary>
    public static string Name => !Edition.IsGeneral ? FIXED_NAME
        : Settings.Default.CompanionName.Length > 0 ? Settings.Default.CompanionName
        : Language.Pick("the mascot", "マスコット");

    /// <summary>Whether moving the audio of the program could also move the one of others.</summary>
    public static bool IsSharedHost => Edition.IsGeneral && IsSharedHostFile(File);

    public static bool IsSharedHostFile(string file)
    {
        return sharedHosts.Contains(Path.GetFileNameWithoutExtension(file));
    }

    /// <summary>Pass empty strings to select nothing.</summary>
    public static void Select(string file, string name)
    {
        Settings.Default.CompanionName = name;
        Settings.Default.CompanionFile = file;
        Logger.Log($"Mascot: {file} ({name})");
    }

    /// <summary>Whether a window can't be streamed as a game, because it belongs to the mascot.</summary>
    public static bool IsProgram(string file)
    {
        return ProcessName.Length > 0 && !IsSharedHost
            && Path.GetFileNameWithoutExtension(file).Equals(ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    public static HashSet<uint> FindProcesses()
    {
        string name = ProcessName;
        if (name.Length == 0)
        {
            return new();
        }
        HashSet<uint> found = AudioCapture.ProcessTree.FindByName(name);
        if (found.Count == 0 && !IsSharedHost)
        {
            return Edition.IsGeneral
                ? CompanionSuccessor.FindProcesses(File, Settings.Default.CompanionName)
                : CompanionSuccessor.FindProcesses(FIXED_PROCESS, FIXED_NAME);
        }
        if (found.Count > 0 && IsSharedHost)
        {
            // For example, the game may also be a Java program
            found.IntersectWith(CompanionList.FindOverlayProcesses());
        }
        return found;
    }

    /// <summary>Selects the new version of the mascot if an update has changed the name of its file. Must be called from the UI thread.</summary>
    /// <returns>True if it has changed.</returns>
    public static bool SelectSuccessor()
    {
        if (!Edition.IsGeneral || CompanionSuccessor.GetFound(File) is not CompanionSuccessor.Successor successor)
        {
            return false;
        }
        CompanionSuccessor.Forget();
        Select(successor.File, successor.Name);
        return true;
    }

    /// <summary>The program may be in another folder after updating it. Don't call it from the UI thread.</summary>
    /// <returns>Path of a file that exists, or null.</returns>
    public static string? FindFile()
    {
        if (System.IO.File.Exists(File))
        {
            return File;
        }
        foreach (uint id in FindProcesses())
        {
            string file = VideoCapture.WindowList.GetProcessFilename(id, "");
            if (System.IO.File.Exists(file))
            {
                return file;
            }
        }
        return null;
    }

    /// <summary>The name that the program gives to itself.</summary>
    public static string GetName(string file, string windowTitle)
    {
        if (IsSharedHostFile(file) && windowTitle.Length > 0)
        {
            return windowTitle;
        }
        try
        {
            string? description = FileVersionInfo.GetVersionInfo(file).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description))
            {
                return description!;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Logger.Log($"Can't read the name of {file}: {e.Message}");
        }
        return Path.GetFileNameWithoutExtension(file);
    }
}
