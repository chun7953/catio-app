using System.Drawing;

using Mono.Options;

namespace DiscordAudioStream;

internal class CommandArguments
{
    private Point? position;
    private string? game;

    public CommandArguments(string[] args)
    {
        bool showHelp = false;

        OptionSet options = new()
        {
            {
                "position=",
                "Move the window to the given {X,Y} coordinates (can be negative).\n"
                    + "--position=0,0 moves the window to the top-left edge of the MAIN screen.",
                v => position = ParsePoint(v)
            },
            {
                "tray",
                "Don't display a notification after starting.",
                v => StartHidden = v != null
            },
            {
                "updated",
                "[Internal] The program has been restarted after an update.",
                v => JustUpdated = v != null
            },
            {
                Installation.UNINSTALL_ARGUMENT.TrimStart('-'),
                "Remove the program from its own folder.",
                v => Uninstall = v != null
            },
            {
                "installed",
                "[Internal] The program has just been copied to its own folder.",
                v => JustInstalled = v != null
            },
            {
                "update-failed=",
                "[Internal] The program has returned to the previous version because the build {NUMBER} didn't work.",
                v =>
                {
                    UpdateFailed = true;
                    Properties.Settings.Default.FailedBuild = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
                }
            },
            {
                "pretend-build=",
                "[Debug] Look for updates as if this was the build {NUMBER}.",
                v => Updater.CurrentBuild = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture)
            },
            {
                "game=",
                "Display the stream when this program {PATH} starts.",
                v => game = v
            },
            {
                "h|help|?",
                "Show this message and exit",
                v => showHelp = v != null
            },
        };

        try
        {
            IEnumerable<string> extra = options.Parse(args);
            foreach (string arg in extra)
            {
                Console.WriteLine($"Warning: Unrecognized argument '{arg}'");
            }
        }
        catch (OptionException e)
        {
            Console.WriteLine(e.Message);
            Console.WriteLine($"Try `{BuildInfo.INTERNAL_NAME}.exe --help' for more information.");
            ExitImmediately = true;
            return;
        }

        if (showHelp)
        {
            PrintHelp(options);
            ExitImmediately = true;
        }
    }

    public bool ExitImmediately { get; private set; }

    public bool StartHidden { get; private set; }

    public bool JustUpdated { get; private set; }

    public bool Uninstall { get; private set; }

    public bool JustInstalled { get; private set; }

    public bool UpdateFailed { get; private set; }

    public void ProcessArgsBeforeMainForm()
    {
        if (game != null)
        {
            WatchedGames.Add(game, "");
        }
    }

    public void ProcessArgsAfterMainForm(MainController controller)
    {
        if (position.HasValue)
        {
            Logger.Log($"-position flag used, moving window to {position.Value}");
            controller.MoveWindow(position.Value);
        }
    }

    private static void PrintHelp(OptionSet options)
    {
        Console.WriteLine($"Usage: {AppDomain.CurrentDomain.FriendlyName} [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        options.WriteOptionDescriptions(Console.Out);
        Console.WriteLine("All options support Unix and Windows styles (-option, --option or /option)");
    }

    private static Point ParsePoint(string str)
    {
        string[] parts = str.Split(',');
        if (parts.Length != 2)
        {
            throw new FormatException("Invalid point format. Expected \"X,Y\".");
        }
        if (!int.TryParse(parts[0], out int x))
        {
            throw new FormatException("Invalid X coordinate.");
        }
        if (!int.TryParse(parts[1], out int y))
        {
            throw new FormatException("Invalid Y coordinate.");
        }
        return new Point(x, y);
    }
}
