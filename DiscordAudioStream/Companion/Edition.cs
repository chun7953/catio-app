namespace DiscordAudioStream;

/// <summary>
/// The same code makes two programs. The normal one is only for the usual mascot. The general one (dotnet build -p:Edition=General)
/// lets the user choose any mascot that follows the mouse, and contains neither the name nor the pictures of any of them.
/// </summary>
internal static class Edition
{
    private const bool GENERAL_EDITION = true;

    // Not a constant, or else the compiler complains about the code of the other edition
    public static bool IsGeneral { get; } = GENERAL_EDITION;
}

/// <summary>What the texts call the program that is drawn over the game, in the current language.</summary>
internal static class Words
{
    public static string Cat => Edition.IsGeneral ? Language.Pick("mascot", "マスコット") : Language.Pick("cat", "猫");

    /// <summary>Explains which mascots can be used.</summary>
    public static string CatInGuide => Edition.IsGeneral ? Language.Pick("mascot that follows your mouse", "マウスについてくるマスコット") : Cat;

    /// <summary>To begin a sentence, or as a label.</summary>
    public static string CapitalCat => Edition.IsGeneral ? Language.Pick("Mascot", "マスコット") : Language.Pick("Cat", "猫");

    /// <summary>The program that appears in the volume mixer of Windows.</summary>
    public static string AudioProgram => Edition.IsGeneral ? Companion.Name : "WebView2";
}
