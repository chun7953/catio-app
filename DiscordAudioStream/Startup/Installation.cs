using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

using Microsoft.Win32;

using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace DiscordAudioStream;

/// <summary>
/// Many people delete a program from their downloads after opening it, as if it was an installer. The first time, Catio
/// copies itself to its own folder and continues from there, so the downloaded file isn't needed anymore.
/// </summary>
internal static class Installation
{
    public const string UNINSTALL_ARGUMENT = "--uninstall";
    private const string FINISH_UNINSTALL_ARGUMENT = "--finish-uninstall";
    private const string FILE_NAME = BuildInfo.APP_NAME + ".exe";
    private const string IMPORT_SUFFIX = ".settings";
    // Windows displays the programs of this key in "Installed apps"
    private const string UNINSTALL_KEY = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + BuildInfo.INTERNAL_NAME;
    private const string WEB_PAGE = "https://github.com/chun7953/catio-app/";
    private const int DELETE_ATTEMPTS = 40;
    private const int DELETE_INTERVAL_MS = 250;

    private static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", BuildInfo.APP_NAME);

    private static string ProgramFile { get; } = Path.Combine(Folder, FILE_NAME);

    private static string Shortcut { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), BuildInfo.APP_NAME + ".lnk");

    private static string CurrentFile { get; } = Assembly.GetExecutingAssembly().Location;

    private static bool IsInstalled => CurrentFile.Equals(ProgramFile, StringComparison.OrdinalIgnoreCase);

    /// <summary>Must be called before using any setting.</summary>
    public static void ImportSettings()
    {
        if (IsInstalled)
        {
            SettingsFile.Import(ProgramFile + IMPORT_SUFFIX);
        }
    }

    /// <summary>Opens the installed program instead of this file, and installs it first if needed.</summary>
    /// <returns>Whether this process must exit. If it's false, the program can be used from where it is.</returns>
    public static bool ContinueFromOwnFolder(string[] args)
    {
        // The other edition is not for downloading, and builds without a number are only for testing
        if (!Edition.IsGeneral || Updater.CurrentBuild == null)
        {
            return false;
        }
        try
        {
            if (IsInstalled)
            {
                Register();
                return false;
            }

            bool install = ReadBuildNumber(ProgramFile) is not int installed || installed < Updater.CurrentBuild;
            if (install)
            {
                Install();
            }
            string arguments = string.Join(" ", args.Select(a => $"\"{a}\""));
            Process.Start(new ProcessStartInfo(ProgramFile, install ? "--installed " + arguments : arguments) { UseShellExecute = false }).Dispose();
            Logger.Log("Continuing from " + ProgramFile);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or System.Security.SecurityException)
        {
            Logger.Log("Cannot use the folder of the program:");
            Logger.Log(e);
            return false;
        }
    }

    /// <summary>Handles the arguments to uninstall the program. Must be called before using any setting.</summary>
    /// <returns>Whether this process must exit.</returns>
    public static bool FinishUninstalling(string[] args)
    {
        if (!args.Contains(FINISH_UNINSTALL_ARGUMENT))
        {
            return false;
        }
        // The process that started this one is exiting
        for (int i = 0; i < DELETE_ATTEMPTS && !TryDeleteFiles(); i++)
        {
            Thread.Sleep(DELETE_INTERVAL_MS);
        }
        return true;
    }

    /// <summary>Only one process can do this, and Catio must not be running.</summary>
    public static void Uninstall()
    {
        if (!IsInstalled)
        {
            return;
        }
        bool accepted = false;
        ShowMessage.Question()
            .Title(BuildInfo.APP_NAME)
            .Text(Language.Pick("Remove Catio from this PC?", "CatioをこのPCから削除しますか？"))
            .IfYes(() => accepted = true)
            .Show(native: true);
        if (!accepted)
        {
            return;
        }

        StartWithWindows.Enabled = false;
        File.Delete(Shortcut);
        // A program can't delete itself while it's running, a copy does it. Windows cleans the temporary files
        string copy = Path.Combine(Path.GetTempPath(), BuildInfo.INTERNAL_NAME + "-uninstall.exe");
        File.WriteAllBytes(copy, File.ReadAllBytes(CurrentFile));
        Process.Start(new ProcessStartInfo(copy, FINISH_UNINSTALL_ARGUMENT) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }).Dispose();
        Registry.CurrentUser.DeleteSubKey(UNINSTALL_KEY, throwOnMissingSubKey: false);
    }

    private static void Install()
    {
        _ = Directory.CreateDirectory(Folder);
        string newFile = ProgramFile + ".new";
        File.WriteAllBytes(newFile, File.ReadAllBytes(CurrentFile));
        File.Delete(ProgramFile);
        File.Move(newFile, ProgramFile);

        // The settings depend on the folder of the program, only the installed one knows where to put them
        SettingsFile.Export(ProgramFile + IMPORT_SUFFIX);
        if (StartWithWindows.Enabled)
        {
            StartWithWindows.Enable(ProgramFile);
        }
        CreateShortcut();
        Logger.Log("Installed in " + Folder);
    }

    private static void CreateShortcut()
    {
        try
        {
            IShellLinkW link = (IShellLinkW)new ShellLink();
            link.SetPath(ProgramFile);
            link.SetWorkingDirectory(Folder);
            ((IPersistFile)link).Save(Shortcut, true);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            Logger.Log("Cannot create the shortcut: " + e.Message);
        }
    }

    private static void Register()
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(UNINSTALL_KEY);
        key.SetValue("DisplayName", BuildInfo.APP_NAME);
        key.SetValue("DisplayVersion", "build " + BuildInfo.BUILD_ID);
        key.SetValue("DisplayIcon", ProgramFile);
        key.SetValue("Publisher", "chun7953");
        key.SetValue("URLInfoAbout", WEB_PAGE);
        key.SetValue("InstallLocation", Folder);
        key.SetValue("UninstallString", $"\"{ProgramFile}\" {UNINSTALL_ARGUMENT}");
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    // Null if the program isn't there, or it's broken
    private static int? ReadBuildNumber(string file)
    {
        if (!File.Exists(file))
        {
            return null;
        }
        try
        {
            // From memory, because the file can't be replaced while it's loaded
            object? number = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(file))
                .GetType(typeof(BuildInfo).FullName)?
                .GetField(nameof(BuildInfo.BUILD_ID))?
                .GetRawConstantValue();
            return int.TryParse(number as string, NumberStyles.None, CultureInfo.InvariantCulture, out int build) ? build : null;
        }
        catch (Exception e) when (e is BadImageFormatException or FileLoadException or FileNotFoundException or TypeLoadException)
        {
            Logger.Log("Cannot read the installed program: " + e.Message);
            return null;
        }
    }

    // Only the files of Catio, and the folder if nothing else is there
    private static bool TryDeleteFiles()
    {
        try
        {
            if (Directory.Exists(Folder))
            {
                foreach (string file in Directory.GetFiles(Folder, BuildInfo.APP_NAME + "*"))
                {
                    File.Delete(file);
                }
                if (!Directory.EnumerateFileSystemEntries(Folder).Any())
                {
                    Directory.Delete(Folder);
                }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
