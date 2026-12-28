using System.ComponentModel;
using System.Diagnostics;

namespace DiscordAudioStream;

internal static class WebPage
{
    /// <summary>Opens it in the browser of the user.</summary>
    public static void Open(string url)
    {
        try
        {
            using Process? browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException)
        {
            Logger.Log($"Windows can't open {url}: {e.Message}");
            ShowMessage.Warning()
                .Title(BuildInfo.APP_NAME)
                .Text(Language.Pick("The browser could not be opened. Open this page yourself:", "ブラウザーを開けませんでした。次のページを自分で開いてください。"))
                .Text(url)
                .Show();
        }
    }
}
