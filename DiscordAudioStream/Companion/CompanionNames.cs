using System.Text.RegularExpressions;

namespace DiscordAudioStream;

/// <summary>Tells from their names whether two files are versions of the same program, and which ones are only installers.</summary>
internal static class CompanionNames
{
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // What changes when a program is downloaded again: "Pet (1)", "Pet - Copy", "Pet_1.2.0_x64", "Pet-v2", "Pet 2.0 beta"
    private static readonly Regex suffix = new(
        @"(\s*\(\d+\)|\s+-\s+(copy|コピー)|[\s_.-]+(x64|x86|x86_64|amd64|arm64|win|win32|win64|windows|portable|(alpha|beta|rc)[.\d]*)|[\s_-]+v?\d+(\.\d+)*|v?\d+(\.\d+)+)$",
        OPTIONS
    );

    // Also the names that the uninstallers use while they are running
    private static readonly Regex installerFile = new(@"(^|[^a-z])(setup|(un)?install(er)?)([^a-z]|$)|(setup|installer)$|^(unins\d+|au_|un_[a-z])$", OPTIONS);
    private static readonly Regex installerName = new(@"\b(setup|(un)?installer)$", OPTIONS);

    // Programs that don't change the name of the tool that they were made with
    private static readonly HashSet<string> genericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "electron", "a tauri app", "tauri app", "godot engine", "nw.js", "nwjs", "love", "python", "autohotkey unicode", "java(tm) platform se binary", "openjdk platform binary",
    };

    /// <summary>
    /// The old file is the path of the program that was selected, which may not exist anymore. The names are the ones that the
    /// programs give to themselves, or the ones of the files if they have none.
    /// </summary>
    public static bool AreSameProduct(string oldFile, string oldName, string newFile, string newName)
    {
        string name = Simplify(newName);
        return name.Equals(Simplify(oldName), StringComparison.OrdinalIgnoreCase)
            && (!genericNames.Contains(name)
                || SimplifyFile(newFile).Equals(SimplifyFile(oldFile), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>They often have the same name as the program that they install, but they are never the mascot.</summary>
    public static bool IsInstaller(string file, string name)
    {
        return Path.GetExtension(file).Equals(".tmp", StringComparison.OrdinalIgnoreCase)
            || installerFile.IsMatch(SimplifyFile(file))
            || installerName.IsMatch(Simplify(name));
    }

    private static string SimplifyFile(string file)
    {
        return Simplify(Path.GetFileNameWithoutExtension(file));
    }

    private static string Simplify(string name)
    {
        string result = name.Trim();
        while (true)
        {
            string shorter = suffix.Replace(result, "");
            // The entire name may look like a version
            if (shorter.Length == 0 || shorter.Length == result.Length)
            {
                return result;
            }
            result = shorter;
        }
    }
}
