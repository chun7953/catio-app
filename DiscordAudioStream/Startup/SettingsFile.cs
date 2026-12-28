using System.Configuration;

using DiscordAudioStream.Properties;

namespace DiscordAudioStream;

/// <summary>Problems with the file of the settings must not close the program, or prevent it from starting.</summary>
internal static class SettingsFile
{
    private const string BROKEN_SUFFIX = ".broken";

    /// <summary>
    /// If the PC is turned off while the settings are being saved, the file may be unreadable, and the program would fail
    /// every time. Moves it away, so that the default settings are used. Must be called before using any setting.
    /// </summary>
    /// <returns>The problem, or null if everything is fine.</returns>
    public static string? Repair()
    {
        try
        {
            _ = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
            return null;
        }
        catch (ConfigurationErrorsException e)
        {
            string? file = e.Filename ?? (e.InnerException as ConfigurationErrorsException)?.Filename;
            // Never touch the file that is next to the program
            if (file == null || !Path.GetFileName(file).Equals("user.config", StringComparison.OrdinalIgnoreCase))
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
