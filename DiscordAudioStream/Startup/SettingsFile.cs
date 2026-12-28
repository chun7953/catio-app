using System.Configuration;
using System.Xml;
using System.Xml.Linq;

using DiscordAudioStream.Properties;

namespace DiscordAudioStream;

/// <summary>Problems with the file of the settings must not close the program, or prevent it from starting.</summary>
internal static class SettingsFile
{
    private const string BROKEN_SUFFIX = ".broken";
    private const string FILE_NAME = "user.config";
    private const string PROGRAM_CONFIG_SUFFIX = ".config";

    /// <summary>
    /// If the PC is turned off while the settings are being saved, the file may be unreadable, and the program would fail
    /// every time. Moves it away, so that the default settings are used. Must be called before using any setting.
    /// </summary>
    /// <returns>The problem, or null if everything is fine.</returns>
    public static string? Repair()
    {
        try
        {
            _ = OpenUserFile();
            _ = MakeIndependent();
            return null;
        }
        catch (ConfigurationErrorsException e)
        {
            string? file = e.Filename ?? (e.InnerException as ConfigurationErrorsException)?.Filename;
            // Never touch the file that is next to the program
            if (file == null || !Path.GetFileName(file).Equals(FILE_NAME, StringComparison.OrdinalIgnoreCase))
            {
                return e.Message;
            }
            try
            {
                File.Copy(file, file + BROKEN_SUFFIX, overwrite: true);
                File.Delete(file);
                return e.Message;
            }
            catch (Exception deleteError) when (deleteError is IOException or UnauthorizedAccessException)
            {
                return e.Message + " " + deleteError.Message;
            }
        }
    }

    /// <summary>
    /// The older versions needed a file next to the program (Catio.exe.config). It only has the default settings, which are
    /// also inside the program, but Windows cannot read the settings of the user without it, unless they are prepared first.
    /// </summary>
    public static void DeleteProgramConfig(string programPath)
    {
        string file = programPath + PROGRAM_CONFIG_SUFFIX;
        if (!File.Exists(file))
        {
            return;
        }
        // Again, because the settings may have been saved for the first time after starting
        string? problem = MakeIndependent();
        if (problem != null)
        {
            Logger.Log("The settings still need the file next to the program: " + problem);
            return;
        }
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Log("Cannot delete the file next to the program: " + e.Message);
        }
    }

    /// <summary>Copies the settings to a file, if there are any.</summary>
    public static void Export(string destination)
    {
        try
        {
            string current = OpenUserFile().FilePath;
            if (File.Exists(current))
            {
                File.Copy(current, destination, overwrite: true);
            }
        }
        catch (Exception e) when (e is ConfigurationErrorsException or IOException or UnauthorizedAccessException)
        {
            Logger.Log("Cannot copy the settings: " + e.Message);
        }
    }

    /// <summary>Uses the settings of a file, unless there are others already, and deletes it.</summary>
    public static void Import(string source)
    {
        if (!File.Exists(source))
        {
            return;
        }
        try
        {
            string current = OpenUserFile().FilePath;
            if (current.Length > 0 && !File.Exists(current))
            {
                _ = Directory.CreateDirectory(Path.GetDirectoryName(current));
                File.Copy(source, current);
            }
            File.Delete(source);
        }
        catch (Exception e) when (e is ConfigurationErrorsException or IOException or UnauthorizedAccessException)
        {
            // Without them, the program starts with the default settings. The logger can't be used yet
            Console.WriteLine("Cannot import the settings: " + e.Message);
        }
    }

    // Writes in the settings of the user what Windows only finds in the file next to the program
    private static string? MakeIndependent()
    {
        try
        {
            string current = OpenUserFile().FilePath;
            if (current.Length == 0)
            {
                return "Windows doesn't say where the settings are";
            }
            // There is a folder for each version, and a new version copies the settings of the previous one
            DirectoryInfo versions = new FileInfo(current).Directory.Parent;
            if (versions.Exists)
            {
                foreach (FileInfo file in versions.GetFiles(FILE_NAME, SearchOption.AllDirectories))
                {
                    DeclareSection(file.FullName);
                }
            }
            return null;
        }
        catch (Exception e) when (e is ConfigurationErrorsException or XmlException or IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    // The same as in App.config. Windows accepts it in both files only if it is identical
    private static void DeclareSection(string file)
    {
        const string LIBRARY = ", System, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

        XDocument document = XDocument.Load(file, LoadOptions.PreserveWhitespace);
        if (document.Root.Element("configSections") != null)
        {
            return;
        }
        document.Root.AddFirst(new XElement("configSections",
            new XElement("sectionGroup",
                new XAttribute("name", "userSettings"),
                new XAttribute("type", "System.Configuration.UserSettingsGroup" + LIBRARY),
                new XElement("section",
                    new XAttribute("name", typeof(Settings).FullName),
                    new XAttribute("type", "System.Configuration.ClientSettingsSection" + LIBRARY),
                    new XAttribute("allowExeDefinition", "MachineToLocalUser"),
                    new XAttribute("requirePermission", "false")))));

        // If the PC is turned off now, one of the two files is complete
        string newFile = file + ".new";
        document.Save(newFile);
        File.Replace(newFile, file, null);
    }

    private static Configuration OpenUserFile()
    {
        return ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
    }

    public static void Save()
    {
        try
        {
            Settings.Default.Save();
        }
        catch (Exception e) when (e is ConfigurationErrorsException or IOException or UnauthorizedAccessException)
        {
            // The settings still work until the program is closed, and they are saved again with the next change
            Logger.Log("Failed to save the settings:");
            Logger.Log(e);
        }
    }
}
