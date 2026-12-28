using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

using DiscordAudioStream.AudioCapture;
using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32;

namespace DiscordAudioStream;

/// <summary>
/// Explains how to stream for the first time. The icon in this window works like the real one: the balls of yarn come out
/// of it, and a window can be assigned to them.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The form disposes its controls")]
internal sealed class GuideForm : Form
{
    private const int WS_EX_TOPMOST = 0x8;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const float DEFAULT_DPI = 96;

    // Pixels of a screen without display scaling
    private const int WIDTH = 480;
    private const int HEIGHT = 440;
    private const int MARGIN = 24;
    private const int BUTTON_HEIGHT = 34;
    private const int FLOOR = 368;
    private const float YARN_ZOOM = 2;
    private const int HIDE_ROW_TOP = 176;
    private const int AUTOMATIC_ROW_TOP = 224;
    private const int AUDIO_PROBLEM_TOP = 324;
    private const int TIP_TOP = 356;

    private const int FRAME_INTERVAL_MS = 33;
    private const int CHECK_INTERVAL_MS = 1500;
    private const int BLINK_EVERY_MS = 3600;
    private const int BLINK_MS = 160;
    private const float ROLL_IN_MS = 1100;
    // Time to see the selected ball before the next question
    private const int ROLL_BACK_AFTER_MS = 1500;
    // The options may appear when the user is already pressing the button
    private const int SEE_OPTIONS_MS = 800;

    private enum Page
    {
        Welcome,
        Checks,
        Yarn,
        Audio,
        Share,
        Switch,
        Register,
        End,
    }

    private static readonly int pageCount = Enum.GetValues(typeof(Page)).Length;

    /// <summary>What can be selected after assigning a window. Automatic is null if it wasn't selected with a ball.</summary>
    private sealed record Options(bool Hidden, bool? Automatic);

    private sealed record AudioSettings(bool Game, bool Cat, bool CatForUser, string? GameVolume, string? CatVolume);

    private sealed record Checks(bool CatIsRunning, bool? CatIsExcluded);

    /// <summary>Everything that changes with the time, to know when it must be drawn again.</summary>
    private sealed record Pose(float RollIn, bool EyesOpen, int ArrowOffset, bool Hovered);

    private readonly YarnSwitcher yarn;
    private readonly Func<string?> getStreamTitle;
    private readonly Func<string?> getAudioProblem;
    private readonly Action<string> setLanguage;
    private readonly AudioTable audioTable;
    private readonly float scale;
    private readonly Font titleFont;
    private readonly Font textFont;
    private readonly Font boldFont;
    private readonly Bitmap[] balls = YarnPicture.LoadBalls();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = FRAME_INTERVAL_MS };
    private readonly Stopwatch timeInPage = Stopwatch.StartNew();
    private readonly Stopwatch timeSinceCheck = Stopwatch.StartNew();
    private readonly PillButton nextButton = new() { Main = true };
    private readonly PillButton backButton = new();
    private readonly PillButton audioButton = new() { Visible = false };
    private readonly PillButton companionButton = new() { Visible = false };
    private readonly PillButton captureButton = new() { Visible = false };
    private readonly PillButton gameAudioButton = new() { Visible = false };
    private readonly PillButton catAudioButton = new() { Visible = false };
    private readonly PillButton catForUserButton = new() { Visible = false };
    private readonly PillButton hideButton = new() { Visible = false };
    private readonly PillButton automaticButton = new() { Visible = false };
    private readonly LinkLabel skipLink = new() { AutoSize = true };
    private readonly LinkLabel audioNotesLink = new() { AutoSize = true, Visible = false };
    private readonly LinkLabel tipLink = new() { AutoSize = true, Visible = false };
    private readonly LinkLabel languageLink = new() { AutoSize = true };
    private Page page;
    private Pose pose = new(0, true, 0, false);
    private Checks? checks;
    private string? audioProblem;
    private string? streamTitle;
    // Null if it isn't the time to ask
    private Options? options;
    private readonly Stopwatch timeSinceStream = new();
    private readonly Stopwatch timeSinceOptions = new();
    private AudioSettings audioSettings;
    private bool checking;

    // getStreamTitle returns the name of what is being streamed, or null. getAudioProblem returns the result of the last
    // check of the audio output, or null
    public GuideForm(Icon icon, YarnSwitcher yarn, Func<string?> getStreamTitle, Func<string?> getAudioProblem, Action solveAudioProblem, Action toggleHidden, Action<string> setLanguage, Action selectCompanion, AudioTable audioTable)
    {
        this.yarn = yarn;
        this.getStreamTitle = getStreamTitle;
        this.getAudioProblem = getAudioProblem;
        this.setLanguage = setLanguage;
        this.audioTable = audioTable;
        audioSettings = GetAudioSettings();

        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = GuideArt.Background;
        uint dpi = PInvoke.GetDpiForWindow(this.HWnd());
        scale = dpi > 0 ? dpi / DEFAULT_DPI : 1;
        ClientSize = new(ToPixels(WIDTH), ToPixels(HEIGHT));

        FontFamily family = SystemFonts.MessageBoxFont.FontFamily;
        titleFont = new(family, 19 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        textFont = new(family, 13.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        boldFont = new(family, 13.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        Font = textFont;
        nextButton.Font = boldFont;

        foreach (LinkLabel link in new[] { skipLink, languageLink, audioNotesLink, tipLink })
        {
            link.BackColor = Color.Transparent;
            link.LinkColor = link.ActiveLinkColor = GuideArt.Gray;
            link.LinkBehavior = LinkBehavior.HoverUnderline;
        }
        Controls.AddRange(new Control[] { nextButton, backButton, audioButton, companionButton, captureButton, gameAudioButton, catAudioButton, catForUserButton, hideButton, automaticButton, skipLink, languageLink, audioNotesLink, tipLink });
        // Nothing else tells that it can be pressed
        tipLink.LinkBehavior = LinkBehavior.AlwaysUnderline;

        nextButton.Click += (sender, e) => GoNext();
        backButton.Click += (sender, e) => GoTo(page - 1);
        audioButton.Click += (sender, e) => solveAudioProblem();
        companionButton.Click += (sender, e) => selectCompanion();
        captureButton.Click += (sender, e) => CompanionNotes.ShowScreenshots(Icon);
        audioNotesLink.LinkClicked += (sender, e) => CompanionNotes.ShowAudio(Icon);
        tipLink.LinkClicked += (sender, e) => ResidentMode.OpenTipPage();
        AddAudioToggle(gameAudioButton, audioTable.ToggleGameInStream);
        AddAudioToggle(catAudioButton, audioTable.ToggleCatInStream);
        AddAudioToggle(catForUserButton, audioTable.ToggleCatForUser);
        hideButton.Click += (sender, e) =>
        {
            toggleHidden();
            RefreshPage();
        };
        automaticButton.Click += (sender, e) =>
        {
            if (yarn.SelectedBall is int ball)
            {
                YarnTargets.ToggleAutomaticStart(ball);
            }
            RefreshPage();
        };
        skipLink.LinkClicked += (sender, e) => Close();
        languageLink.LinkClicked += (sender, e) => this.setLanguage(Language.IsJapanese ? Language.ENGLISH : Language.JAPANESE);
        timer.Tick += (sender, e) => NextFrame();
        RefreshPage();
    }

    /// <summary>Whether the volumes of the table must be updated.</summary>
    public bool ShowsVolumes => Visible && page == Page.Audio;

    private void AddAudioToggle(PillButton button, Action toggle)
    {
        button.Click += (sender, e) =>
        {
            toggle();
            // The problem may be a different one now
            _ = Check();
            RefreshPage();
        };
    }

    private AudioSettings GetAudioSettings()
    {
        Properties.Settings settings = Properties.Settings.Default;
        return new(settings.StreamGameAudio, settings.StreamCatAudio, !settings.SilenceCat, audioTable.GameVolume, audioTable.CatVolume);
    }

    // It must not be possible to confuse it with the stream window: Discord doesn't list the tool windows
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams result = base.CreateParams;
            result.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
            return result;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        timeInPage.Restart();
        timer.Start();
        _ = Check();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        // They are in another window, and would stay behind
        yarn.RollBack();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        timer.Stop();
        yarn.RollBack();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            timer.Dispose();
            titleFont.Dispose();
            textFont.Dispose();
            boldFont.Dispose();
            foreach (Bitmap ball in balls)
            {
                ball.Dispose();
            }
        }
    }

    private int ToPixels(float pixels)
    {
        return (int)Math.Round(pixels * scale);
    }

    private void GoNext()
    {
        if (page == Page.Yarn && getStreamTitle() != null)
        {
            if (options == null)
            {
                // Don't skip the options, they are displayed when the balls are not in front of them
                yarn.RollBack();
                RefreshPage();
            }
            if (options != null && timeSinceOptions.ElapsedMilliseconds < SEE_OPTIONS_MS)
            {
                return;
            }
        }
        GoTo(page + 1);
    }

    private void GoTo(Page newPage)
    {
        yarn.RollBack();
        if ((int)newPage >= pageCount)
        {
            Close();
            return;
        }
        page = newPage;
        timeInPage.Restart();
        RefreshPage();
    }

    // CHECKS

    private async Task Check()
    {
        if (checking)
        {
            return;
        }
        checking = true;
        timeSinceCheck.Restart();
        try
        {
            checks = await ThreadLoads.RunInBackground("Guide checks", () =>
            {
                AudioOutput.CheckProblem();
                return new Checks(Companion.FindProcesses().Count > 0, CatOverlay.CheckExclusion());
            }).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            Logger.Log("Failed to check what the guide needs, trying again later:");
            Logger.Log(e);
        }
        finally
        {
            checking = false;
        }
        if (!IsDisposed)
        {
            RefreshPage();
        }
    }

    private bool IsReady => checks != null && checks.CatIsRunning && checks.CatIsExcluded == false && audioProblem == null;

    // ANIMATION

    private void NextFrame()
    {
        if (page is Page.Checks or Page.Audio && timeSinceCheck.ElapsedMilliseconds > CHECK_INTERVAL_MS)
        {
            _ = Check();
        }
        if (page == Page.Yarn && getStreamTitle() is string newTitle && newTitle != streamTitle)
        {
            timeSinceStream.Restart();
        }
        if (timeSinceStream.ElapsedMilliseconds > ROLL_BACK_AFTER_MS)
        {
            timeSinceStream.Reset();
            yarn.RollBack();
        }
        if (getStreamTitle() != streamTitle || GetOptions() != options || (page == Page.Audio && GetAudioSettings() != audioSettings))
        {
            RefreshPage();
        }
        long now = timeInPage.ElapsedMilliseconds;
        // In the page of the yarn it sleeps until it is pressed, like the icon while there is no stream
        bool awake = page != Page.Yarn || yarn.IsOut || streamTitle != null;
        bool blinking = !HousePicture.IsUsed && now % BLINK_EVERY_MS > BLINK_EVERY_MS - BLINK_MS;
        bool pressHint = page == Page.Yarn && !yarn.IsOut && streamTitle == null;
        Pose newPose = new(
            page == Page.Welcome ? Math.Min(1, now / ROLL_IN_MS) : 1,
            awake && !blinking,
            pressHint ? ToPixels((float)Math.Abs(Math.Sin(now / 320.0)) * 8) : 0,
            page == Page.Yarn && IsOnCat(PointToClient(Cursor.Position))
        );
        if (newPose != pose)
        {
            pose = newPose;
            Cursor = pose.Hovered ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    private Options? GetOptions()
    {
        return page == Page.Yarn && getStreamTitle() != null && !yarn.IsOut
            ? new(Properties.Settings.Default.HideStreamWindow, yarn.SelectedBall is int ball ? YarnTargets.StartsAutomatically(ball) : null)
            : null;
    }

    private PointF CatCenter => page switch
    {
        Page.Yarn => new(WIDTH / 2, FLOOR - 32),
        Page.Welcome => new(WIDTH / 2, FLOOR - 64),
        _ => new(MARGIN + 34, FLOOR - 30),
    };

    private float CatSize => page switch
    {
        Page.Yarn => 60,
        Page.Welcome => 124,
        _ => 56,
    };

    private bool IsOnCat(Point position)
    {
        float half = CatSize / 2 * scale;
        return Math.Abs(position.X - (CatCenter.X * scale)) <= half && Math.Abs(position.Y - (CatCenter.Y * scale)) <= half;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (page == Page.Yarn && e.Button == MouseButtons.Left && IsOnCat(e.Location))
        {
            yarn.ToggleAt(PointToScreen(new(ToPixels(CatCenter.X), ToPixels(CatCenter.Y))), YARN_ZOOM);
        }
    }

    // CONTENTS

    /// <summary>Must be called after changing the language too.</summary>
    public void RefreshPage()
    {
        audioProblem = checks == null ? null : getAudioProblem();
        streamTitle = getStreamTitle();
        Options? newOptions = GetOptions();
        if (options == null && newOptions != null)
        {
            timeSinceOptions.Restart();
        }
        options = newOptions;
        audioSettings = GetAudioSettings();

        Text = Language.Pick("Getting started", "はじめてのCatio");
        languageLink.Text = Language.Pick("日本語", "English");
        languageLink.Location = new(ClientSize.Width - languageLink.PreferredWidth - ToPixels(10), ToPixels(8));
        skipLink.Text = Language.Pick("Skip", "スキップ");
        skipLink.Visible = page != Page.End;
        skipLink.Location = new(ToPixels(MARGIN), ToPixels(HEIGHT - 20 - (BUTTON_HEIGHT / 2)) - (skipLink.PreferredHeight / 2));
        nextButton.Text = page switch
        {
            Page.Welcome => Language.Pick("Start", "はじめる"),
            Page.Yarn when streamTitle == null => Language.Pick("Do it later", "あとで登録する"),
            Page.End => Language.Pick("Finish", "おわる"),
            _ => Language.Pick("Next", "次へ"),
        };
        backButton.Text = Language.Pick("Back", "戻る");
        backButton.Visible = page != Page.Welcome;
        PlaceButton(nextButton, ClientSize.Width - ToPixels(MARGIN));
        PlaceButton(backButton, nextButton.Left - ToPixels(8));

        audioButton.Text = Language.Pick("Fix it", "直し方");
        audioButton.Visible = page is Page.Checks or Page.Audio && audioProblem != null;
        PlaceRowButton(audioButton, page == Page.Audio ? AUDIO_PROBLEM_TOP : GetRowTop(2));
        PlaceToggle(gameAudioButton, 0, audioSettings.Game);
        PlaceToggle(catAudioButton, 1, audioSettings.Cat);
        PlaceToggle(catForUserButton, 2, audioSettings.CatForUser);
        companionButton.Text = Companion.IsSelected ? Language.Pick("Change", "変える") : Language.Pick("Select", "選ぶ");
        companionButton.Visible = page == Page.Checks && Edition.IsGeneral;
        PlaceRowButton(companionButton, GetRowTop(0));
        captureButton.Text = Language.Pick("Fix it", "直し方");
        captureButton.Visible = page == Page.Checks && Companion.IsSelected && checks?.CatIsExcluded == true;
        PlaceRowButton(captureButton, GetRowTop(1));
        audioNotesLink.Text = CompanionNotes.AudioTitle;
        audioNotesLink.Visible = page == Page.Audio;
        audioNotesLink.Location = new(ClientSize.Width - ToPixels(MARGIN) - audioNotesLink.PreferredWidth, ToPixels(GetRowTop(3) + 4));
        tipLink.Text = Language.Pick("If you like me, you can support me with a tip (Ko-fi)", "気に入ってもらえたら、チップで応援できます（Ko-fi）");
        tipLink.Visible = page == Page.End;
        tipLink.Location = new((ClientSize.Width - tipLink.PreferredWidth) / 2, ToPixels(TIP_TOP));
        hideButton.Text = GetToggleText(options?.Hidden);
        hideButton.Visible = options != null;
        PlaceRowButton(hideButton, HIDE_ROW_TOP);
        automaticButton.Text = GetToggleText(options?.Automatic);
        automaticButton.Visible = options?.Automatic != null;
        PlaceRowButton(automaticButton, AUTOMATIC_ROW_TOP);
        Invalidate();
    }

    private void PlaceToggle(PillButton button, int row, bool isOn)
    {
        button.Text = GetToggleText(isOn);
        button.Visible = page == Page.Audio;
        PlaceRowButton(button, GetRowTop(row));
    }

    private static string GetToggleText(bool? isOn)
    {
        return isOn == true ? Language.Pick("Turn off", "オフにする") : Language.Pick("Turn on", "オンにする");
    }

    private void PlaceRowButton(PillButton button, float rowTop)
    {
        button.Size = new(TextRenderer.MeasureText(button.Text, Font).Width + ToPixels(22), ToPixels(26));
        button.Location = new(ClientSize.Width - ToPixels(MARGIN + 12) - button.Width, ToPixels(rowTop + 9));
        button.BackColor = Color.White;
    }

    private void PlaceButton(PillButton button, int right)
    {
        button.Size = new(TextRenderer.MeasureText(button.Text, button.Font).Width + ToPixels(36), ToPixels(BUTTON_HEIGHT));
        button.Location = new(right - button.Width, ToPixels(HEIGHT - 20 - BUTTON_HEIGHT));
    }

    private (string Title, string Text) GetSpeech()
    {
        return page switch
        {
            Page.Welcome => (
                Language.Pick("Hello, I'm Catio!", "はじめまして、Catioです"),
                Language.Pick(
                    $"I put your game and the {Words.CatInGuide} together in one window, so that you can stream both.\nLet me show you how, step by step.",
                    $"ゲームと{Words.CatInGuide}をひとつにまとめて、いっしょに配信できます。\nかんたんな準備を、順番にご案内しますね。"
                )
            ),
            Page.Checks when IsReady => (
                Language.Pick("Everything is ready!", "準備はばっちりです"),
                Language.Pick("Let's go to the next step.", "このまま、次へ進んでください。")
            ),
            Page.Checks => (
                Language.Pick("First, let me check 3 things", "まず、3つだけ確認しますね"),
                Language.Pick("They get a check mark when they are ready. You can also do this later.", "用意ができると、チェックが付きます。\nあとから直しても大丈夫です。")
            ),
            Page.Yarn when streamTitle != null && options == null => (
                Language.Pick("There it is!", "映りました！"),
                Language.Pick($"\"{streamTitle}\" is in the stream window.", $"「{streamTitle}」を配信用画面に出しています。")
            ),
            Page.Yarn when streamTitle != null => (
                Language.Pick("There it is!", "映りました！"),
                Language.Pick(
                    $"\"{streamTitle}\" is in the stream window.\nYou can select this now, or later in the menu.",
                    $"「{streamTitle}」を配信用画面に出しています。\nついでに、ここで決めておけます。あとからも変えられます。"
                )
            ),
            Page.Yarn when yarn.IsOut => (
                Language.Pick("Press any ball of yarn", "好きな毛糸玉を押してください"),
                Language.Pick("Select your game in the list. Other windows are fine too.\nThat ball will remember it.", "一覧から、ゲームを選びます。ゲーム以外でも大丈夫です。\n選んだ画面は、その玉に登録されます。")
            ),
            Page.Yarn => (
                Language.Pick("Press my icon", "アイコンを押してみてください"),
                Language.Pick("Balls of yarn will roll out. They select what to stream.\nIf no game is running now, you can do it later.", "毛糸玉がころがり出てきて、映す画面を登録できます。\n現在ゲームなどを起動していないなら、あとでも大丈夫です。")
            ),
            Page.Audio when audioProblem != null => (
                Language.Pick("Who should hear what?", "音の設定をしましょう"),
                Language.Pick($"{audioProblem}.\nPress \"Fix it\" to see what to do.", $"{audioProblem}。\n「直し方」を押すと、手順が出ます。")
            ),
            Page.Audio => (
                Language.Pick("Who should hear what?", "音の設定をしましょう"),
                Language.Pick($"Make the game and the {Words.Cat} play a sound. If the volumes move, they are in the stream.", $"ゲームと{Words.Cat}の音を鳴らしてみてください。\n音量の数字が動けば、配信に入っています。")
            ),
            Page.Share => (
                Language.Pick("In Discord, share \"Catio\"", "Discordでは「Catio」を選びます"),
                Language.Pick("When you share your screen, select the window called \"Catio\", not the game.\nIn OBS, use a window capture.", "画面共有で、ゲームではなく「Catio」という画面を選んでください。\nOBSでは「ウィンドウキャプチャ」で選びます。")
            ),
            Page.Switch => (
                Language.Pick("You can switch during the stream", "配信中も、画面を切り替えられます"),
                Language.Pick("Just press another ball of yarn.\nYou don't need to share again in Discord.", "別の毛糸玉を選び直すだけです。\nDiscordで選び直す必要はありません。")
            ),
            Page.Register => (
                Language.Pick("It's handy to add me as a game", "ゲームに登録すると便利です"),
                Language.Pick("Do this after sharing me once. Next time, you can start from \"Catio\" at the bottom left of Discord.", "一度「Catio」を共有したあとに、やってみてください。\n次からは、Discordの左下の「Catio」から、すぐ配信できます。")
            ),
            _ => (
                Language.Pick("That's all!", "これで準備はおしまいです"),
                Language.Pick("I live at the bottom right of the screen. If you can't see me, look behind the \"^\".\nYou can open this guide again from \"Help\" in my menu.", "いつもは、画面の右下にいます。見えないときは「^」の中です。\nこの案内は、メニューの「困ったとき」からまた見られます。")
            ),
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        DrawSpeech(g);
        switch (page)
        {
            case Page.Welcome:
                DrawWelcome(g);
                break;
            case Page.Checks:
                DrawChecks(g);
                break;
            case Page.Yarn:
                DrawFloor(g);
                if (!yarn.IsOut && streamTitle == null)
                {
                    GuideArt.DrawArrow(g, new(CatCenter.X * scale, ((CatCenter.Y - 42) * scale) - pose.ArrowOffset), scale);
                }
                DrawOptions(g);
                break;
            case Page.Audio:
                DrawAudio(g);
                break;
            case Page.Share:
                DrawShare(g);
                break;
            case Page.Switch:
                DrawSwitch(g);
                break;
            case Page.Register:
                DrawRegister(g);
                break;
            default:
                DrawTaskbar(g);
                break;
        }
        if (page != Page.End)
        {
            GuideArt.DrawCat(g, new(CatCenter.X * scale, CatCenter.Y * scale), CatSize * scale * (pose.Hovered ? 1.08f : 1), pose.EyesOpen);
        }
        DrawPageDots(g);
    }

    private void DrawSpeech(Graphics g)
    {
        (string title, string text) = GetSpeech();
        const int PADDING = 16;
        int width = ClientSize.Width - (ToPixels(MARGIN) * 2);
        int textWidth = width - (ToPixels(PADDING) * 2);
        const TextFormatFlags FLAGS = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        int titleHeight = TextRenderer.MeasureText(g, title, titleFont, new Size(textWidth, int.MaxValue), FLAGS).Height;
        int textHeight = TextRenderer.MeasureText(g, text, textFont, new Size(textWidth, int.MaxValue), FLAGS).Height;
        Rectangle box = new(ToPixels(MARGIN), ToPixels(32), width, ToPixels(PADDING) + titleHeight + ToPixels(6) + textHeight + ToPixels(PADDING));
        // The cat of the pages with a picture is next to it, so the tail points to where it is
        PointF tail = new(CatCenter.X * scale, box.Bottom + (12 * scale));
        GuideArt.DrawBubble(g, box, page == Page.End ? new(WIDTH / 2 * scale, tail.Y) : tail, scale);
        Rectangle titleArea = new(box.X + ToPixels(PADDING), box.Y + ToPixels(PADDING), textWidth, titleHeight);
        TextRenderer.DrawText(g, title, titleFont, titleArea, GuideArt.Black, FLAGS);
        TextRenderer.DrawText(g, text, textFont, new Rectangle(titleArea.X, titleArea.Bottom + ToPixels(6), textWidth, textHeight), GuideArt.Black, FLAGS);
    }

    private void DrawFloor(Graphics g)
    {
        using Pen pen = new(Color.FromArgb(232, 214, 172), 2 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, MARGIN * scale, FLOOR * scale, (WIDTH - MARGIN) * scale, FLOOR * scale);
    }

    private void DrawWelcome(Graphics g)
    {
        DrawFloor(g);
        const float SIZE = 46;
        float[] places = { 66, 126, 354, 414 };
        // They come from outside of the window, slower at the end
        float remaining = (1 - pose.RollIn) * (1 - pose.RollIn);
        for (int i = 0; i < balls.Length; i++)
        {
            float side = i < balls.Length / 2 ? -1 : 1;
            float distance = side * remaining * WIDTH / 2;
            float turn = distance / (SIZE * (float)Math.PI) * 360;
            GuideArt.DrawBall(g, balls[i], new((places[i] + distance) * scale, (FLOOR - (SIZE / 2)) * scale), SIZE * scale, (i * 80) + turn);
        }
    }

    private static float GetRowTop(int row)
    {
        return 158 + (row * 48);
    }

    private void DrawChecks(Graphics g)
    {
        bool hasAllAudio = Properties.Settings.Default.StreamGameAudio && Properties.Settings.Default.StreamCatAudio;
        string checkingText = Language.Pick("Checking...", "確認しています...");
        if (Edition.IsGeneral)
        {
            DrawMascotChecks(g, checkingText);
        }
        else
        {
            DrawCatChecks(g, checkingText);
        }
        DrawCheck(
            g, 2, checks == null ? null : audioProblem == null,
            Language.Pick("The audio is ready", "音の準備ができている"),
            checks == null ? checkingText : audioProblem ?? (hasAllAudio ? Language.Pick($"The stream has the audio of the game and the {Words.Cat}.", $"ゲームと{Words.Cat}の音が、配信に入ります。") : "")
        );
    }

    private void DrawAudio(Graphics g)
    {
        DrawCheck(
            g, 0, audioSettings.Game ? true : null,
            Language.Pick("Game audio in the stream", "ゲームの音を配信に入れる"),
            GetVolumeText(audioSettings.Game, audioSettings.GameVolume)
        );
        DrawCheck(
            g, 1, audioSettings.Cat ? true : null,
            Language.Pick($"{Words.CapitalCat} audio in the stream", $"{Words.Cat}の音を配信に入れる"),
            GetVolumeText(audioSettings.Cat, audioSettings.CatVolume)
        );
        DrawCheck(
            g, 2, audioSettings.CatForUser ? true : null,
            Language.Pick($"I hear the {Words.Cat} too", $"{Words.Cat}の音を自分も聞く"),
            audioSettings.CatForUser ? Language.Pick("You also hear it.", "自分にも聞こえます。")
                // It may not be true, and the text above explains it
                : audioProblem != null ? ""
                : Language.Pick("You don't hear it.", "自分には聞こえません。")
        );
    }

    private static string GetVolumeText(bool isInStream, string? volume)
    {
        return !isInStream ? Language.Pick("It's not in the stream.", "配信には入りません。")
            : volume == null ? Language.Pick("The volume appears while streaming.", "画面を映すと、音量が出ます。")
            : Language.Pick($"Volume in the last 10 s: {volume}", $"直近10秒の音量: {volume}");
    }

    private void DrawMascotChecks(Graphics g, string checkingText)
    {
        const int MAX_LENGTH = 22;
        string name = Companion.Name.Length > MAX_LENGTH ? Companion.Name.Substring(0, MAX_LENGTH) + "…" : Companion.Name;
        if (!Companion.IsSelected)
        {
            DrawCheck(
                g, 0, false,
                Language.Pick("Select the mascot", "マスコットを選ぶ"),
                Language.Pick("Start it first, then press the button.", "起動してから、ボタンを押してください。")
            );
            DrawCheck(g, 1, null, Language.Pick("It appears in screenshots", "スクリーンショットに映る"), Language.Pick("I can see this after you select it.", "選ぶと確認できます。"));
            return;
        }
        DrawCheck(
            g, 0, checks?.CatIsRunning,
            Language.Pick($"Mascot: {name}", $"マスコット: {name}"),
            checks == null ? checkingText : checks.CatIsRunning ? Language.Pick("It is running.", "起動しています。") : Language.Pick("Please start it.", "起動してください。")
        );
        DrawCheck(
            g, 1, !checks?.CatIsExcluded,
            Language.Pick("It appears in screenshots", "スクリーンショットに映る"),
            checks == null ? checkingText : checks.CatIsExcluded switch
            {
                true => Language.Pick("It must be allowed in its settings.", "アプリの設定で、許可が必要です。"),
                false => "",
                _ => Language.Pick("I can see this when the mascot is on the screen.", "マスコットが画面に出ると確認できます。"),
            }
        );
    }

    private void DrawCatChecks(Graphics g, string checkingText)
    {
        DrawCheck(
            g, 0, checks?.CatIsRunning,
            Language.Pick($"{Companion.Name} is running", $"{Companion.Name}が起動している"),
            checks == null ? checkingText : checks.CatIsRunning ? "" : Language.Pick("Please start it.", "起動してください。")
        );
        DrawCheck(
            g, 1, !checks?.CatIsExcluded,
            Language.Pick("\"Show in screenshots\" is on", "「Show in screenshots」がオン"),
            checks == null ? checkingText : checks.CatIsExcluded switch
            {
                true => Language.Pick($"Turn it on in the settings of {Companion.Name}.", $"{Companion.Name}の設定で、オンにしてください。"),
                false => "",
                _ => Language.Pick($"I can see this when the {Words.Cat} is on the screen.", $"{Words.Cat}が画面に出ると確認できます。"),
            }
        );
    }

    private void DrawCheck(Graphics g, int row, bool? done, string title, string details)
    {
        DrawRow(g, GetRowTop(row), done, title, details);
    }

    // With a number instead of the mark if it is a step
    private void DrawRow(Graphics g, float top, bool? done, string title, string details, int? step = null)
    {
        RectangleF box = new(MARGIN * scale, top * scale, (WIDTH - (MARGIN * 2)) * scale, 44 * scale);
        GuideArt.DrawBox(g, box, 10 * scale, Color.White);
        PointF mark = new((MARGIN + 24) * scale, (top + 22) * scale);
        if (step is int number)
        {
            GuideArt.DrawNumber(g, mark, scale, number, boldFont);
        }
        else
        {
            GuideArt.DrawMark(g, mark, scale, done);
        }
        const TextFormatFlags FLAGS = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        int x = ToPixels(MARGIN + 46);
        if (details.Length == 0)
        {
            TextRenderer.DrawText(g, title, boldFont, new Rectangle(x, (int)box.Y, (int)box.Width, (int)box.Height), GuideArt.Black, FLAGS | TextFormatFlags.VerticalCenter);
            return;
        }
        TextRenderer.DrawText(g, title, boldFont, new Point(x, ToPixels(top + 4)), GuideArt.Black, FLAGS);
        TextRenderer.DrawText(g, details, textFont, new Point(x, ToPixels(top + 23)), GuideArt.Gray, FLAGS);
    }

    private void DrawOptions(Graphics g)
    {
        if (options == null)
        {
            return;
        }
        DrawRow(
            g, HIDE_ROW_TOP, options.Hidden ? true : null,
            Language.Pick("Hide the stream window behind the game", "配信用画面をゲームの後ろに隠す"),
            Language.Pick("The stream still shows everything.", "隠しても、配信にはそのまま映ります。")
        );
        if (options.Automatic is bool automatic)
        {
            DrawRow(
                g, AUTOMATIC_ROW_TOP, automatic ? true : null,
                Language.Pick("Open it when the game starts", "ゲームを開いたら、自動で映す"),
                Language.Pick("Next time you don't need the balls of yarn.", "次からは、毛糸玉を押さなくても映ります。")
            );
        }
    }

    // The two windows that Discord offers
    private void DrawShare(Graphics g)
    {
        const float TOP = 176;
        const float TILE_WIDTH = 154;
        const float PICTURE_HEIGHT = 92;
        for (int i = 0; i < 2; i++)
        {
            bool isCatio = i == 1;
            float x = MARGIN + 92 + (i * (TILE_WIDTH + 24));
            RectangleF tile = new((x - 8) * scale, (TOP - 8) * scale, (TILE_WIDTH + 16) * scale, (PICTURE_HEIGHT + 42) * scale);
            GuideArt.DrawBox(g, tile, 10 * scale, Color.White, isCatio ? GuideArt.Yellow : null, 3 * scale);
            GuideArt.DrawGame(g, new(x * scale, TOP * scale, TILE_WIDTH * scale, PICTURE_HEIGHT * scale), scale, isCatio);
            Rectangle name = new(ToPixels(x), ToPixels(TOP + PICTURE_HEIGHT + 2), ToPixels(TILE_WIDTH), ToPixels(30));
            TextRenderer.DrawText(g, isCatio ? "Catio" : Language.Pick($"Game (no {Words.Cat})", $"ゲーム（{Words.Cat}なし）"), isCatio ? boldFont : textFont, name, isCatio ? GuideArt.Black : GuideArt.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (isCatio)
            {
                GuideArt.DrawMark(g, new(tile.Right - (6 * scale), tile.Y + (6 * scale)), scale * 1.2f, done: true);
            }
        }
    }

    private void DrawSwitch(Graphics g)
    {
        DrawRow(
            g, GetRowTop(0), null,
            Language.Pick("Assign the other window to another ball first", "先に、別の玉へ画面を登録しておく"),
            Language.Pick("Press an empty ball, or use \"Balls of yarn\" in the menu.", "空きの玉を押すか、メニューの「毛糸玉」で選びます。"), 1
        );
        DrawRow(
            g, GetRowTop(1), null,
            Language.Pick("Press that ball during the stream", "配信中に、その玉を押す"),
            Language.Pick("The stream shows the other window.", "配信に映る画面が切り替わります。"), 2
        );
        DrawRow(
            g, GetRowTop(2), false,
            Language.Pick("Don't press the spinning ball again", "回っている玉は、もう一度押さない"),
            Language.Pick("That closes the stream window. Do it when you finish.", "配信用画面が閉じます。やめるときに押してください。")
        );
        const float SIZE = 40;
        for (int i = 0; i < balls.Length; i++)
        {
            GuideArt.DrawBall(g, balls[i], new((166 + (i * 66)) * scale, (FLOOR - 30) * scale), SIZE * scale, i * 80);
        }
    }

    // The names are those of Discord
    private void DrawRegister(Graphics g)
    {
        DrawRow(
            g, GetRowTop(0), null,
            Language.Pick("Open \"Registered Games\"", "「登録済みのゲーム」を開く"),
            Language.Pick("In the settings of Discord (the gear at the bottom left).", "Discordの設定（左下の歯車）の中にあります。"), 1
        );
        DrawRow(g, GetRowTop(1), null, Language.Pick("Press \"Add it!\"", "「追加する！」を押す"), "", 2);
        DrawRow(
            g, GetRowTop(2), null,
            Language.Pick("Select \"Catio\" and add it", "「Catio」を選んで追加する"),
            Language.Pick("It is in the list while the stream window is open.", "配信用画面を出している間、一覧に出ます。"), 3
        );
        Rectangle note = new(ToPixels(MARGIN + 80), ToPixels(312), ToPixels(WIDTH - (MARGIN * 2) - 80), ToPixels(52));
        TextRenderer.DrawText(
            g, Language.Pick("Discord only shows the name there, without my icon.\nYour friends may see \"Playing Catio\".", "左下には名前だけが出て、アイコンは付きません。\n友だちに「Catioをプレイ中」と見えることがあります。"),
            textFont, note, GuideArt.Gray, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter
        );
    }

    // The bottom right corner of the screen
    private void DrawTaskbar(Graphics g)
    {
        const float TOP = 302;
        const float ICON_X = 268;
        RectangleF bar = new(MARGIN * scale, TOP * scale, (WIDTH - (MARGIN * 2)) * scale, 44 * scale);
        GuideArt.DrawBox(g, bar, 8 * scale, GuideArt.Black);
        const TextFormatFlags CENTER = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        using (Pen pen = new(Color.White, 2 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            float y = TOP + 22;
            g.DrawLines(pen, new[] { new PointF(226 * scale, (y + 3) * scale), new PointF(232 * scale, (y - 3) * scale), new PointF(238 * scale, (y + 3) * scale) });
        }
        TextRenderer.DrawText(g, "12:34", textFont, new Rectangle(ToPixels(WIDTH - MARGIN - 80), (int)bar.Y, ToPixels(70), (int)bar.Height), Color.White, CENTER);
        GuideArt.DrawCat(g, new(ICON_X * scale, (TOP + 22) * scale), 28 * scale, pose.EyesOpen);
        GuideArt.DrawArrow(g, new(ICON_X * scale, (TOP - 8) * scale), scale);

        DrawClick(g, 92, Language.Pick("Left click", "左クリック"), Language.Pick("Balls of yarn", "毛糸玉を出す"));
        DrawClick(g, WIDTH - 180, Language.Pick("Right click", "右クリック"), Language.Pick("Settings", "設定を開く"));

        void DrawClick(Graphics graphics, float left, string click, string action)
        {
            RectangleF box = new((left - 40) * scale, 194 * scale, 168 * scale, 58 * scale);
            GuideArt.DrawBox(graphics, box, 12 * scale, Color.White);
            TextRenderer.DrawText(graphics, click, textFont, new Rectangle((int)box.X, (int)box.Y + ToPixels(6), (int)box.Width, ToPixels(22)), GuideArt.Gray, CENTER);
            TextRenderer.DrawText(graphics, action, boldFont, new Rectangle((int)box.X, (int)box.Y + ToPixels(28), (int)box.Width, ToPixels(24)), GuideArt.Black, CENTER);
        }
    }

    private void DrawPageDots(Graphics g)
    {
        const float DISTANCE = 13;
        const float SIZE = 7;
        float x = 128;
        float y = HEIGHT - 20 - (BUTTON_HEIGHT / 2);
        for (int i = 0; i < pageCount; i++)
        {
            using SolidBrush brush = new(i == (int)page ? GuideArt.Yellow : Color.FromArgb(232, 214, 172));
            g.FillEllipse(brush, (x + (i * DISTANCE)) * scale, (y - (SIZE / 2)) * scale, SIZE * scale, SIZE * scale);
        }
    }
}
