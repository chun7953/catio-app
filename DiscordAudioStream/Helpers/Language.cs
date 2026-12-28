using DiscordAudioStream.Properties;

namespace DiscordAudioStream;

/// <summary>The language of the texts that are displayed to the user. The log is always in English.</summary>
internal static class Language
{
    // Saved in the settings
    public const string ENGLISH = "en";
    public const string JAPANESE = "ja";

    public static bool IsJapanese => Settings.Default.Language == JAPANESE;

    public static string Pick(string english, string japanese)
    {
        return IsJapanese ? japanese : english;
    }
}
