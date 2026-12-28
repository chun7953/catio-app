using System.Diagnostics;
using System.Windows.Forms;

using CustomComponents;

using DiscordAudioStream.Properties;

using Windows.Win32;
using Windows.Win32.UI.HiDpi;

namespace DiscordAudioStream;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (Installation.FinishUninstalling(args))
        {
            return;
        }
        // Before anything else, because everything uses the settings
        Installation.ImportSettings();
        string? settingsProblem = SettingsFile.Repair();
        Logger.Log($"Started Main method. Arguments: [{args.CommaSeparated()}]");
        ExceptionHandler.Register();
        if (settingsProblem != null)
        {
            Logger.Log("The settings could not be read and have been reset: " + settingsProblem);
        }
        Logger.Log(BuildInfo.FullInfo);
        bool hasConsole = RedirectConsoleOutput();
        CheckFrameworkVersion();
        InitializeSettings();

        CommandArguments consoleArgs = new(args);
        if (consoleArgs.ExitImmediately)
        {
            Logger.EmptyLine();
            Logger.Log("Exiting as requested by command line arguments.");
            if (hasConsole)
            {
                // The shell prompt was skipped, so it has to be triggered manually. Only now: later, the user would be playing
                SendKeys.SendWait("{ENTER}");
            }
            return;
        }

        if (SingleInstance.IsOtherEditionRunning())
        {
            Logger.Log("The other edition is running.");
            if (!consoleArgs.StartHidden)
            {
                ShowMessage.Information()
                    .Title(BuildInfo.APP_NAME)
                    .Text(Language.Pick("The usual Catio is running. Exit it first (right-click its icon), then open this one again.", "いつものCatioが動いています。先にそちらを、アイコンの右クリックから終了して、もう一度開いてください。"))
                    .Show(native: true);
            }
            return;
        }

        using SingleInstance instance = new();
        if (!instance.IsFirst)
        {
            Logger.Log("Already running.");
            if (consoleArgs.Uninstall)
            {
                ShowMessage.Information()
                    .Title(BuildInfo.APP_NAME)
                    .Text(Language.Pick("Catio is running. Exit it first (right-click its icon), then remove it again.", "Catioが動いています。先にアイコンの右クリックから終了して、もう一度削除してください。"))
                    .Show(native: true);
                return;
            }
            if (!consoleArgs.StartHidden)
            {
                instance.RequestOpen();
                if (instance.IsOtherElevated)
                {
                    ShowMessage.Information()
                        .Title(BuildInfo.APP_NAME)
                        .Text(Language.Pick("Catio is already running as administrator. Use its icon at the bottom right of the screen.", "Catioは、管理者としてすでに動いています。画面右下のアイコンから操作してください。"))
                        .Show(native: true);
                }
            }
            return;
        }

        if (consoleArgs.Uninstall)
        {
            Installation.Uninstall();
            return;
        }
        // After an update, the old version is waiting for this process
        if (!consoleArgs.JustUpdated && !consoleArgs.UpdateFailed && Installation.ContinueFromOwnFolder(args))
        {
            return;
        }

        EnableNativeStyles();
        UserInterfaceContext.Install();

        consoleArgs.ProcessArgsBeforeMainForm();
        using MainForm mainForm = new(IsDarkTheme, consoleArgs.JustUpdated)
        {
            UpdateFailed = consoleArgs.UpdateFailed,
            JustInstalled = consoleArgs.JustInstalled,
            ShowTrayHint = !consoleArgs.StartHidden && !consoleArgs.JustUpdated
        };
        mainForm.Load += (sender, e) => consoleArgs.ProcessArgsAfterMainForm(mainForm.Controller);
        mainForm.Shown += (sender, e) => ExceptionHandler.StartupDone();
        mainForm.Shown += (sender, e) => instance.OnOpenRequested(() => InvokeOnUI.RunAsync(mainForm.OpenedAgain));
        Application.Run(mainForm);

        if (mainForm.RestartArguments != null)
        {
            mainForm.Dispose();
            instance.Release();
            Logger.Log("Restarting to finish the update");
            UpdateGuard.StartNewVersion(mainForm.RestartArguments);
        }
    }

    private static bool IsDarkTheme => Settings.Default.Theme switch
    {
        0 => DarkThemeManager.IsDarkTheme(),
        1 => false,
        _ => true,
    };

    private static void EnableNativeStyles()
    {
        try
        {
            PInvoke.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)
                .AssertSuccess("Failed to set DPI awareness context");
        }
        catch (EntryPointNotFoundException)
        {
            Logger.Log("SetProcessDpiAwarenessContext not found. This is normal on Windows 7.");
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
    }

    /// <returns>Whether the program was started from a console.</returns>
    private static bool RedirectConsoleOutput()
    {
        if (!PInvoke.AttachConsole(PInvoke.ATTACH_PARENT_PROCESS))
        {
            return false;
        }

        // Skip shell prompt
        Console.WriteLine();
        Console.WriteLine();
        return true;
    }

    private static void CheckFrameworkVersion()
    {
        if (FrameworkInfo.VersionIsSupported)
        {
            return;
        }
        ShowMessage.Warning()
            .Title(".NET Framework runtime not found")
            .Text("This application requires .NET Framework 4.7.2 or newer to work properly.")
            .Text("Do you want to open the download page?")
            .IfYes(() =>
            {
                _ = Process.Start(Resources.URL_NETFrameworkDownloadLink);
                Environment.Exit(0);
            })
            .AcceptByDefault()
            .Show(native: true);
    }

    private static void InitializeSettings()
    {
        if (Settings.Default.NeedsSettingsUpgrade)
        {
            try
            {
                Settings.Default.Upgrade();
            }
            catch (ArgumentNullException)
            {
                Logger.Log("Settings upgrade failed. Attempting to reset settings.");
                ResetSettings();
            }
            Settings.Default.NeedsSettingsUpgrade = false;
        }
        if (Edition.IsGeneral && !Settings.Default.GeneralDefaultsSet)
        {
            // The user wants to hear a mascot, unless they say otherwise
            Settings.Default.SilenceCat = false;
            Settings.Default.GeneralDefaultsSet = true;
        }
        // Everything until now is saved together
        SettingsFile.Save();
        Settings.Default.PropertyChanged += (sender, e) => SettingsFile.Save();
    }

    private static void ResetSettings()
    {
        try
        {
            Settings.Default.Reset();
            Settings.Default.Save();
        }
        catch (Exception ex)
        {
            Logger.Log("Failed to reset settings:");
            Logger.Log(ex);
        }
    }

    private static string CommaSeparated(this string[] list)
    {
        return string.Join(", ", list.Select(a => $"'{a}'")); // "'a', 'b', 'c'"
    }
}
