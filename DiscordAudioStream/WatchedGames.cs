using DiscordAudioStream.Properties;
using DiscordAudioStream.VideoCapture;

namespace DiscordAudioStream;

/// <summary>The games that the user has selected. The stream starts when any of them is opened.</summary>
internal static class WatchedGames
{
    public sealed record Game(string File, string Title)
    {
        public string Name => Title.Length > 0 ? Title : Path.GetFileNameWithoutExtension(File);

        public bool HasFile(string filename)
        {
            return string.Equals(File, filename, StringComparison.OrdinalIgnoreCase);
        }
    }

    // It can't be part of a file name, and it is removed from the titles
    private const char SEPARATOR = '>';

    /// <summary>The last one that was streamed is the first one.</summary>
    public static IReadOnlyList<Game> All => Settings.Default.WatchedGame
        .Split(SEPARATOR)
        .Select(hash => new Game(WindowList.GetFilenameFromHash(hash), WindowList.GetTitleFromHash(hash).Trim()))
        .Where(game => game.File.Length > 0)
        .ToList();

    /// <summary>Adds a game, or moves it to the first place. If the title is empty, keeps the current one.</summary>
    public static void Add(string filename, string title)
    {
        IReadOnlyList<Game> games = All;
        string newTitle = title.Replace(SEPARATOR.ToString(), "");
        if (newTitle.Length == 0)
        {
            newTitle = games.FirstOrDefault(g => g.HasFile(filename))?.Title ?? "";
        }
        Save(new[] { new Game(filename, newTitle) }.Concat(games.Where(g => !g.HasFile(filename))));
        Logger.Log("The stream will be displayed when this game starts: " + filename);
    }

    public static void Remove(string filename)
    {
        Save(All.Where(g => !g.HasFile(filename)));
        Logger.Log("This game won't start the stream anymore: " + filename);
    }

    private static void Save(IEnumerable<Game> games)
    {
        string value = string.Join(SEPARATOR.ToString(), games.Select(g => WindowList.HashFromFilename(g.File) + g.Title));
        if (Settings.Default.WatchedGame != value)
        {
            Settings.Default.WatchedGame = value;
        }
    }
}
