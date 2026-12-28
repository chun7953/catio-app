using System.Windows.Forms;

namespace DiscordAudioStream;

internal static class ExceptionHandler
{
    private const string TRACE_FILE_NAME = BuildInfo.INTERNAL_NAME + "_stack_trace.txt";

    private static bool crashDuringStartup = true;

    public static void Register()
    {
        Application.ThreadException += (sender, e) => HandleException(e.Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        AppDomain.CurrentDomain.UnhandledException += CurrentDomainUnhandledException;
    }

    public static void StartupDone()
    {
        crashDuringStartup = false;
    }

    private static void CurrentDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            HandleException(ex);
        }
    }

    private static void HandleException(Exception exception)
    {
        try
        {
            HandleExceptionUnsafe(exception);
        }
        catch (Exception e)
        {
            Logger.Log("ERROR WHILE HANDLING EXCEPTION:");
            Logger.Log(e);
            Logger.Log("ORIGINAL EXCEPTION BEING HANDLED:");
            Logger.Log(exception);
        }
        Environment.Exit(1);
    }

    private static void HandleExceptionUnsafe(Exception exception)
    {
        Logger.Log("Unhandled exception caught, outputting stack trace...");

        string tracePath = WriteStackTrace(exception);

        if (UpdateGuard.IsBeingTested())
        {
            Logger.Log("This version was just installed, returning to the old one");
            return;
        }

        ShowMessage.Error()
            .Title(Pick("Catio Error", "Catioのエラー"))
            .Text(Pick("Catio has to close because of an error:", "エラーが起きたため、Catioを終了します。"))
            .Text(exception.Message)
            .Text(Pick("Click OK to open a file with the details:", "OKを押すと、エラーの詳しい内容を書いたファイルが開きます。"))
            .Text(tracePath)
            .Show();
        OpenFile(tracePath);

        if (crashDuringStartup && !Properties.Settings.Default.OutputLogFile)
        {
            Thread.Sleep(500);
            ShowMessage.Question()
                .Title(Pick("Catio Error", "Catioのエラー"))
                .Text(Pick("The error happened while Catio was starting.", "Catioの起動中に起きたエラーです。"))
                .Text(Pick("Do you want to save a log from now on, to find the cause?", "原因を調べるために、次から動作の記録をファイルに残しますか？"))
                .IfYes(() => Properties.Settings.Default.OutputLogFile = true)
                .Show();
        }
    }

    // The error may be in the settings, which contain the language
    private static string Pick(string english, string japanese)
    {
        try
        {
            return Language.Pick(english, japanese);
        }
        catch (System.Configuration.ConfigurationErrorsException)
        {
            return english;
        }
    }

    private static string WriteStackTrace(Exception exception)
    {
        // The user may send this file to others, and the name of this folder is often the name of the user
        string userFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string contents = $"{exception}\n\n{BuildInfo.FullInfo}";
        contents = userFolder.Length > 0 ? contents.Replace(userFolder, "%USERPROFILE%") : contents;
        // Not the current folder, which is the one of Windows when the program starts with the PC
        string tracePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, TRACE_FILE_NAME);
        try
        {
            File.WriteAllText(tracePath, contents);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            tracePath = Path.Combine(Path.GetTempPath(), TRACE_FILE_NAME);
            File.WriteAllText(tracePath, contents);
        }
        Logger.Log("  Stack trace written to: " + tracePath);
        return tracePath;
    }

    private static void OpenFile(string path)
    {
        _ = System.Diagnostics.Process.Start(path);
    }
}
