using System.Globalization;

using DiscordAudioStream.Properties;
using DiscordAudioStream.VideoCapture;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>The windows that the user has assigned to the balls of yarn. Nothing else can be selected with them.</summary>
internal static class YarnTargets
{
    public const int COUNT = 4;

    public enum State
    {
        Empty,
        Ready,
        Minimized,
        NotFound,
        /// <summary>The program has several windows, and it is not possible to know which one was assigned.</summary>
        Ambiguous,
    }

    public sealed record Target(State State, HWND Window, string Title, string File)
    {
        public static readonly Target Empty = new(State.Empty, HWND.Null, "", "");
    }

    // It can't be part of a file name, and it is removed from the titles
    private const char SEPARATOR = '>';

    private static string[] Saved
    {
        get
        {
            string[] values = Settings.Default.PawTargets.Split(SEPARATOR);
            Array.Resize(ref values, COUNT);
            return values.Select(v => v ?? "").ToArray();
        }
    }

    public static string GetTitle(int ball)
    {
        string title = WindowList.GetTitleFromHash(Saved[ball]);
        return title.Length > 0 ? title : Path.GetFileNameWithoutExtension(GetFile(ball));
    }

    /// <returns>Empty if nothing is assigned.</returns>
    public static string GetFile(int ball)
    {
        return WindowList.GetFilenameFromHash(Saved[ball]);
    }

    public static void Assign(int ball, HWND window, string file, string title)
    {
        string handle = ((IntPtr)window).ToInt64().ToString(CultureInfo.InvariantCulture);
        Replace(ball, handle + WindowList.HashFromFilename(file) + title.Replace(SEPARATOR.ToString(), ""));
        Logger.Log($"Ball {ball + 1}: {file}");
    }

    public static void Clear(int ball)
    {
        Replace(ball, "");
    }

    public static bool HasAny => Saved.Any(s => WindowList.GetFilenameFromHash(s).Length > 0);

    /// <returns>Null if the program is not assigned.</returns>
    public static int? FindBall(string file)
    {
        int ball = Array.FindIndex(Saved, s => string.Equals(WindowList.GetFilenameFromHash(s), file, StringComparison.OrdinalIgnoreCase));
        return ball >= 0 && file.Length > 0 ? ball : null;
    }

    /// <returns>Whether the stream starts when the program of this ball is opened. It is the same for all of its windows.</returns>
    public static bool StartsAutomatically(int ball)
    {
        string file = GetFile(ball);
        return file.Length > 0 && WatchedGames.All.Any(g => g.HasFile(file));
    }

    public static void ToggleAutomaticStart(int ball)
    {
        if (StartsAutomatically(ball))
        {
            WatchedGames.Remove(GetFile(ball));
            return;
        }
        WatchedGames.Add(GetFile(ball), GetTitle(ball));
        // Otherwise, nothing would happen
        Settings.Default.AutoShowStream = true;
    }

    /// <summary>
    /// The games that start the stream can only be changed with the balls, so all of them need one. They may be from an
    /// older version, or from the command line.
    /// </summary>
    public static void AdoptWatchedGames()
    {
        foreach (WatchedGames.Game game in WatchedGames.All)
        {
            string[] saved = Saved;
            if (saved.Any(s => game.HasFile(WindowList.GetFilenameFromHash(s))))
            {
                continue;
            }
            int ball = Array.FindIndex(saved, s => WindowList.GetFilenameFromHash(s).Length == 0);
            if (ball >= 0)
            {
                // The window is not known, it is found with the file and the title
                Save(ball, WindowList.HashFromFilename(game.File) + game.Title);
                Logger.Log($"Ball {ball + 1}: {game.File} (remembered game)");
            }
            else
            {
                WatchedGames.Remove(game.File);
            }
        }
    }

    private static void Replace(int ball, string value)
    {
        string previous = GetFile(ball);
        Save(ball, value);
        if (previous.Length > 0 && !Saved.Any(s => string.Equals(WindowList.GetFilenameFromHash(s), previous, StringComparison.OrdinalIgnoreCase)))
        {
            WatchedGames.Remove(previous);
        }
    }

    private static void Save(int ball, string value)
    {
        string[] values = Saved;
        values[ball] = value;
        Settings.Default.PawTargets = string.Join(SEPARATOR.ToString(), values);
    }

    /// <summary>Finds the assigned windows. It can be slow, call it from a background thread.</summary>
    public static IReadOnlyList<Target> Find()
    {
        string[] saved = Saved;
        List<(HWND Handle, string Title, string File)> windows = MenuLists.GetWindows().Select(w => (w.Handle, w.Title, w.Filename)).ToList();
        return saved.Select(s => Find(s, windows)).ToList();
    }

    private static Target Find(string saved, List<(HWND Handle, string Title, string File)> windows)
    {
        string file = WindowList.GetFilenameFromHash(saved);
        string title = WindowList.GetTitleFromHash(saved);
        if (file.Length == 0)
        {
            return Target.Empty;
        }
        windows = windows.Where(w => string.Equals(w.File, file, StringComparison.OrdinalIgnoreCase)).ToList();
        string handle = saved.Substring(0, saved.IndexOf('|'));
        // The title of a browser changes all the time, so the window itself is more reliable while it is open
        List<(HWND Handle, string Title, string File)> matches = windows
            .Where(w => ((IntPtr)w.Handle).ToInt64().ToString(CultureInfo.InvariantCulture) == handle)
            .ToList();
        if (matches.Count == 0)
        {
            matches = windows.Count == 1 ? windows : windows.Where(w => w.Title == title).ToList();
        }
        if (matches.Count != 1)
        {
            // Never guess, another window of the same program could be private
            return new(windows.Count == 0 ? State.NotFound : State.Ambiguous, HWND.Null, title, file);
        }
        (HWND window, string currentTitle, _) = matches[0];
        return new(PInvoke.IsIconic(window) ? State.Minimized : State.Ready, window, currentTitle, file);
    }
}
