using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

using DiscordAudioStream.AudioCapture;
using DiscordAudioStream.Properties;
using DiscordAudioStream.VideoCapture;
using DiscordAudioStream.VideoCapture.CaptureStrategy;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace DiscordAudioStream;

/// <summary>
/// Keeps Catio in the notification area and displays the stream when one of the selected games starts.
/// All methods must be called from the UI thread.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The menu disposes its items")]
internal sealed class ResidentMode : IDisposable
{
    private const int SEARCH_INTERVAL_MS = 2000;
    private const int BLINK_MS = 180;
    private const int FOLLOW_INTERVAL_MS = 150;
    private const int UPDATE_INTERVAL_MS = 60 * 60 * 1000;
    private const int AUDIO_CHECK_INTERVAL_MS = 8000;
    private const int FREQUENT_AUDIO_CHECKS = 10;
    private const int WORKS_AFTER_MS = 10_000;
    private const int OLD_VERSION_EXIT_MS = 3000;
    private const int UPDATE_RETRY_MS = 60 * 1000;
    private const int MAX_SILENCE_ATTEMPTS = 5;
    private const int ABORTED_AGAIN_MS = 30_000;

    private readonly MainForm form;
    private readonly NotifyIcon icon;
    private TrayIcons icons;
    private TrayIcons.State iconState = TrayIcons.State.Waiting;
    private readonly ContextMenuStrip menu = new();
    private readonly MenuCloser menuCloser;
    private MenuLists lists = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = SEARCH_INTERVAL_MS };
    private readonly System.Windows.Forms.Timer followTimer = new() { Interval = FOLLOW_INTERVAL_MS };
    // How long the cat of the icon closes its eyes when the user selects another window
    private readonly System.Windows.Forms.Timer blinkTimer = new() { Interval = BLINK_MS };
    private bool blinking;
    private readonly System.Windows.Forms.Timer updateTimer = new() { Interval = UPDATE_INTERVAL_MS };
    private readonly ToolStripMenuItem updateItem = new();
    private readonly ToolStripMenuItem aboutMenu = new();
    private readonly ToolStripMenuItem audioReportItem = new();
    private readonly ToolStripMenuItem guideItem = new();
    private GuideForm? guide;
    private readonly ToolStripMenuItem clicksHelpItem = new();
    private readonly ToolStripMenuItem aboutItem = new();
    private readonly ToolStripMenuItem tipItem = new();
    private readonly ToolStripMenuItem sponsorItem = new();
    private readonly ToolStripMenuItem exitItem = new();
    private readonly CompanionSelector companion;
    private readonly ToolStripMenuItem audioMenu = new();
    private readonly ToolStripMenuItem displayMenu = new();
    private readonly ToolStripMenuItem startMenu = new();
    private readonly ToolStripMenuItem helpMenu = new();
    // Both languages, so that it can be found without understanding the current one
    private readonly ToolStripMenuItem languageMenu = new("Language / 言語");
    private readonly ToolStripMenuItem englishItem = new("English");
    private readonly ToolStripMenuItem japaneseItem = new("日本語");
    private readonly YarnSwitcher yarn;
    private readonly ToolStripMenuItem[] toggles;
    private readonly ToolStripMenuItem[] submenus;
    private bool updating;
    private (Updater.Build Build, byte[] Zip)? pendingUpdate;
    private readonly ToolStripMenuItem statusItem = new() { Enabled = false };
    private readonly ToolStripMenuItem problemItem = new() { ForeColor = Color.Firebrick, Visible = false };
    // Only while the new version waits for the end of the stream
    private readonly ToolStripMenuItem pendingUpdateItem = new() { Visible = false };
    private Action? solveProblem;
    private readonly ToolStripMenuItem startItem = new();
    private readonly ToolStripMenuItem autoShowItem = new();
    private readonly ToolStripMenuItem startWithWindowsItem = new();

    private readonly ToolStripMenuItem qualityItem = new();
    private readonly QualityTable qualityTable;
    private readonly ToolStripMenuItem gpuItem = new();
    private readonly ToolStripMenuItem hideItem = new();
    private readonly ToolStripMenuItem peekItem = new();
    private readonly ToolStripMenuItem cursorItem = new();
    private readonly AudioTable audioTable;
    private bool checkingAudio;
    private bool reporting;
    private readonly System.Diagnostics.Stopwatch timeSinceAudioCheck = new();
    private int audioChecks;
    private bool outputWarningShown;
    private bool excludedWarningShown;
    private HashSet<uint> lastCatProcesses = new();
    private bool silenceCatFailed;
    // The permissions of a process never change
    private (uint Game, HashSet<uint> Cat) checkedPermissions = (0, new());
    private bool catMissesClicks;
    private bool clicksWarningShown;
    private int silenceCatAttempts;
    private bool wasStreaming;
    private readonly ToolStripMenuItem audioOutputItem = new();

    // Game windows that must not be displayed automatically, because the user has closed the stream or opened the settings
    private readonly HashSet<HWND> dismissedWindows = new();
    private HWND lastCandidate;
    // The last window that could not be captured although it was open
    private HWND lastAborted;
    private readonly System.Diagnostics.Stopwatch timeSinceAborted = new();
    // Empty if it isn't known
    private string streamedName = "";

    public ResidentMode(MainForm form)
    {
        this.form = form;
        ThreadLoads.Register("Window and menu");

        startItem.Font = new Font(startItem.Font, FontStyle.Bold);
        startItem.Click += (sender, e) =>
        {
            if (form.Controller.IsStreaming)
            {
                _ = form.Controller.Stop();
            }
            else if (!YarnSwitcher.HasAny)
            {
                ShowGuide();
            }
            else
            {
                ShowStreamNow();
            }
        };
        problemItem.Click += (sender, e) => solveProblem?.Invoke();
        autoShowItem.Click += (sender, e) => Settings.Default.AutoShowStream = !Settings.Default.AutoShowStream;
        startWithWindowsItem.Click += (sender, e) => StartWithWindows.Enabled = !StartWithWindows.Enabled;
        gpuItem.Click += (sender, e) =>
        {
            Settings.Default.GpuDisplay = !Settings.Default.GpuDisplay;
            form.Controller.RefreshGpuWindow();
        };
        audioReportItem.Click += async (sender, e) => await ShowAudioReport().ConfigureAwait(true);
        guideItem.Click += (sender, e) => ShowGuide();
        clicksHelpItem.Click += (sender, e) => ShowClicksHelp();
        aboutItem.Click += (sender, e) => form.ShowAbout();
        tipItem.Click += (sender, e) => OpenTipPage();
        sponsorItem.Click += (sender, e) => OpenSponsorPage();
        exitItem.Click += (sender, e) => form.Exit();

        audioTable = new(
            toggleCatForUser: async () => await ToggleSilenceCat().ConfigureAwait(true),
            toggleGameInStream: () =>
            {
                Settings.Default.StreamGameAudio = !Settings.Default.StreamGameAudio;
                RestartStreamAudio();
            },
            toggleCatInStream: () =>
            {
                Settings.Default.StreamCatAudio = !Settings.Default.StreamCatAudio;
                RestartStreamAudio();
            }
        );
        qualityTable = new(form.Controller, RefreshOptions);
        qualityItem.DropDownItems.AddRange(new ToolStripItem[] { qualityTable, new ToolStripSeparator(), qualityTable.DiscordAdvice, qualityTable.VideoAdvice });
        companion = CreateCompanionSelector();
        audioMenu.DropDownItems.AddRange(new ToolStripItem[] { audioTable, new ToolStripSeparator(), audioOutputItem, companion.AudioNotes });
        OpenOnHover(audioOutputItem);
        displayMenu.DropDownItems.AddRange(new ToolStripItem[] { hideItem, peekItem, cursorItem, new ToolStripSeparator(), gpuItem });
        startMenu.DropDownItems.AddRange(new ToolStripItem[] { autoShowItem, startWithWindowsItem });
        helpMenu.DropDownItems.AddRange(new ToolStripItem[] { guideItem, clicksHelpItem, audioReportItem });
        aboutMenu.DropDownItems.AddRange(new ToolStripItem[] { updateItem, aboutItem, new ToolStripSeparator(), tipItem, sponsorItem });
        languageMenu.DropDownItems.AddRange(new ToolStripItem[] { englishItem, japaneseItem });
        englishItem.Click += (sender, e) => SetLanguage(Language.ENGLISH);
        japaneseItem.Click += (sender, e) => SetLanguage(Language.JAPANESE);
        yarn = new YarnSwitcher(() => form.Controller.StreamedWindow, SwitchTo, () => form.Controller.Stop());
        toggles = yarn.Toggles.Concat(new[] { hideItem, peekItem, cursorItem, autoShowItem, startWithWindowsItem, gpuItem }).ToArray();
        submenus = new[] { audioMenu, yarn.Menu, displayMenu, startMenu, helpMenu };
        menu.Items.AddRange(new ToolStripItem[]
        {
            statusItem, problemItem, pendingUpdateItem, startItem, new ToolStripSeparator(),
            yarn.Menu, companion.Menu, qualityItem, audioMenu, displayMenu, startMenu, new ToolStripSeparator(),
            languageMenu, helpMenu, aboutMenu, exitItem
        });
        // Several options can be changed without opening the menu again
        menu.Closing += KeepOpenAfterToggle;
        foreach (ToolStripMenuItem submenu in submenus)
        {
            submenu.DropDown.Closing += KeepOpenAfterToggle;
        }
        hideItem.Click += (sender, e) => ToggleHidden();
        peekItem.Click += (sender, e) => form.Controller.Placement.Peeking = !form.Controller.Placement.Peeking;
        cursorItem.Click += (sender, e) => form.Controller.SetCapturingCursor(!Settings.Default.CaptureCursor);
        foreach (ToolStripMenuItem toggle in toggles)
        {
            // It is the last handler, the setting has already been changed
            toggle.Click += (sender, e) => RefreshOptions();
        }
        updateItem.Click += async (sender, e) => await UpdateFromMenu().ConfigureAwait(true);
        pendingUpdateItem.Click += async (sender, e) => await CheckForUpdates(quiet: false, canCloseSettings: true).ConfigureAwait(true);
        updateTimer.Tick += async (sender, e) => await CheckForUpdates(quiet: true).ConfigureAwait(true);
        menu.Opening += (sender, e) => RefreshMenu();
        menu.Opening += async (sender, e) => await RefreshLists().ConfigureAwait(true);
        menuCloser = new(menu);

        icons = new(form.Icon);
        // Without Text, because the user doesn't want a tooltip. The state is in the icon and in the menu
        icon = new() { Icon = icons.Get(iconState), ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (sender, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                yarn.Toggle(icon);
            }
        };

        // The program may have been moved or updated
        if (StartWithWindows.Enabled)
        {
            StartWithWindows.Enabled = true;
        }

        timer.Tick += (sender, e) => RefreshStatus();
        timer.Tick += async (sender, e) => await SearchGame().ConfigureAwait(true);
        timer.Tick += async (sender, e) => await SilenceCat().ConfigureAwait(true);
        timer.Start();
        followTimer.Tick += (sender, e) =>
        {
            if (form.Controller.IsStreaming)
            {
                form.Controller.Placement.FollowMinimizedGame();
            }
            if (AreVolumesVisible)
            {
                RefreshVolume();
            }
            if (!menu.Visible && !form.Visible)
            {
                followTimer.Stop();
            }
        };
        menu.Opened += (sender, e) => followTimer.Start();
        form.VisibleChanged += (sender, e) => followTimer.Start();
        blinkTimer.Tick += (sender, e) => OpenEyes();
        RefreshTexts();
        // The first time is slower, do it now instead of when the user opens the menu
        RefreshMenu();
        _ = RefreshLists();
        _ = companion.LoadIcon();
    }

    /// <summary>Contains everything that is needed to use the program.</summary>
    public ContextMenuStrip Menu => menu;

    public void Dispose()
    {
        timer.Dispose();
        updateTimer.Dispose();
        followTimer.Dispose();
        blinkTimer.Dispose();
        SilentMonitor.Release();
        guide?.Dispose();
        icon.Visible = false;
        icon.Dispose();
        icons.Dispose();
        yarn.Dispose();
        menuCloser.Dispose();
        menu.Dispose();
        companion.Dispose();
    }

    /// <summary>The game that is being streamed, or the ones that would be.</summary>
    private string GameName
    {
        get
        {
            const int MAX_LENGTH = 24;
            IReadOnlyList<WatchedGames.Game> games = WatchedGames.All;
            bool selectedWithYarn = form.Controller.IsStreaming && yarn.HasSelected;
            string name = selectedWithYarn ? yarn.SelectedTitle : streamedName.Length > 0 ? streamedName : games.Count == 0 ? "" : games[0].Name;
            string shortName = name.Length > MAX_LENGTH ? name.Substring(0, MAX_LENGTH) + "…" : name;
            return form.Controller.IsStreaming || games.Count <= 1 ? shortName : Language.Pick($"{shortName} + {games.Count - 1} more", $"{shortName} ほか{games.Count - 1}個");
        }
    }

    private static List<string> GameFiles => WatchedGames.All.Select(g => g.File).ToList();

    /// <summary>Don't display the current game windows again, unless the games are restarted.</summary>
    public void DismissRunningGames()
    {
        dismissedWindows.UnionWith(WindowList.FindWindows(GameFiles).Select(w => w.Window));
    }

    private void KeepOpenAfterToggle(object sender, ToolStripDropDownClosingEventArgs e)
    {
        if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
        {
            e.Cancel = submenus
                .Select(m => m.DropDown)
                .Any(d => d.Visible && toggles.Contains(d.GetItemAt(d.PointToClient(Cursor.Position))));
        }
    }

    public void ShowInstalled()
    {
        Toast.Display(form.Icon, 20_000, Language.Pick("Catio is installed", "Catioをインストールしました"), Language.Pick("You can delete the Catio.exe that you downloaded. From now on, open \"Catio\" in the Start menu.", "ダウンロードしたCatio.exeは、消しても大丈夫です。次からは、スタートメニューの「Catio」で開けます。"));
    }

    public void ShowHowToUse()
    {
        if (form.Controller.IsStreaming)
        {
            Toast.Display(form.Icon, 5000, Language.Pick("The stream window is open", "配信用画面を出しています"), Language.Pick("Select \"Catio\" in Discord or OBS to stream it. Right-click this icon to change the settings.", "DiscordやOBSで「Catio」を選ぶと配信できます。操作は、このアイコンを右クリックします。"));
        }
        else if (!YarnSwitcher.HasAny && !Settings.Default.SeenGuide)
        {
            ShowGuide();
        }
        else if (!YarnSwitcher.HasAny)
        {
            Toast.Display(form.Icon, 5000, Language.Pick("Catio is running", "Catioは起動しています"), Language.Pick("Left-click this icon and press a ball of yarn to select what to stream.", "このアイコンを左クリックして毛糸玉を押すと、映す画面を選べます。"));
        }
        else if (WatchedGames.All.Count == 0)
        {
            Toast.Display(form.Icon, 5000, Language.Pick("Catio is running", "Catioは起動しています"), Language.Pick("Left-click this icon and press a ball of yarn to select what to stream.", "このアイコンを左クリックして毛糸玉を押すと、映す画面を選べます。"));
        }
        else
        {
            Toast.Display(form.Icon, 5000, Language.Pick("Catio is running", "Catioは起動しています"), Language.Pick($"Waiting for {GameName}. Right-click this icon to change the settings.", GameName + "が開くのを待っています。設定を変えるには、このアイコンを右クリックしてください。"));
        }
    }

    public static void OpenTipPage()
    {
        WebPage.Open("https://ko-fi.com/chun7953");
    }

    private static void OpenSponsorPage()
    {
        WebPage.Open("https://github.com/sponsors/chun7953");
    }

    private void ToggleHidden()
    {
        Settings.Default.HideStreamWindow = !Settings.Default.HideStreamWindow;
        if (form.Controller.IsStreaming)
        {
            form.Controller.Placement.SetHidden(Settings.Default.HideStreamWindow);
        }
    }

    private void ShowGuide()
    {
        Settings.Default.SeenGuide = true;
        if (guide == null || guide.IsDisposed)
        {
            guide = new(form.Icon, yarn, () => form.Controller.IsStreaming ? GameName : null, GetAudioProblem, ShowAudioHelp, ToggleHidden, SetLanguage, companion.ShowPicker, audioTable);
        }
        guide.Show();
        guide.Activate();
    }

    public void ShowFirstTimeHint()
    {
        if (Settings.Default.SeenTrayHint)
        {
            return;
        }
        Settings.Default.SeenTrayHint = true;
        Toast.Display(form.Icon, 5000, Language.Pick("Catio is running", "Catioは起動しています"), Language.Pick("To exit, right-click this icon and select \"Exit Catio\".", "終了するには、このアイコンを右クリックして「Catioを終了」を選びます。"));
    }

    public void WarnAboutAudio(bool cat)
    {
        Toast.Display(form.Icon, 5000, cat ? Language.Pick($"Could not capture the {Words.Cat} audio", $"{Words.Cat}の音を取り込めませんでした") : Language.Pick("Could not capture the game audio", "ゲームの音を取り込めませんでした"), Language.Pick("The picture and the other audio are still in the stream.", "ほかの音と映像は、そのまま配信に入ります。"), warning: true);
    }

    public async void StartUpdates(bool justUpdated, bool updateFailed)
    {
        updateTimer.Start();
        if (updateFailed)
        {
            Toast.Display(form.Icon, 5000, Language.Pick("Went back to the previous version", "前の版に戻しました"), Language.Pick($"Build {Settings.Default.FailedBuild} did not start, so build {BuildInfo.BUILD_ID} is used.", $"build {Settings.Default.FailedBuild} が起動しなかったため、build {BuildInfo.BUILD_ID} を使います。"), warning: true);
        }
        if (justUpdated)
        {
            Toast.Display(form.Icon, 5000, Language.Pick("Catio was updated", "Catioを更新しました"), Language.Pick($"This is build {BuildInfo.BUILD_ID}.", $"build {BuildInfo.BUILD_ID} になりました。"));
            // The old version is waiting for this, see UpdateGuard
            await Task.Delay(WORKS_AFTER_MS).ConfigureAwait(true);
            UpdateGuard.ReportThatItWorks();
            await Task.Delay(OLD_VERSION_EXIT_MS).ConfigureAwait(true);
        }
        Updater.DeleteOldFiles(Application.ExecutablePath);
        if (!justUpdated)
        {
            await CheckForUpdates(quiet: true, canCloseSettings: true).ConfigureAwait(true);
        }
    }

    private async Task UpdateFromMenu()
    {
        await CheckForUpdates(quiet: false, canCloseSettings: true).ConfigureAwait(true);
    }

    private async Task CheckForUpdates(bool quiet, bool canCloseSettings = false)
    {
        if (updating || Updater.CurrentBuild == null)
        {
            return;
        }
        updating = true;
        try
        {
            if (pendingUpdate == null)
            {
                Updater.Build latest = await Updater.GetLatestBuild().ConfigureAwait(true);
                Logger.Log($"Latest build: {latest.Number}. Current build: {Updater.CurrentBuild}");
                bool failedBefore = latest.Number == Settings.Default.FailedBuild;
                if (latest.Number <= Updater.CurrentBuild || (failedBefore && quiet))
                {
                    if (!quiet)
                    {
                        // The user is waiting for the answer
                        NoticeForm.Display(Language.Pick("Catio is up to date", "最新版です"), Language.Pick($"You are using build {Updater.CurrentBuild}.", $"build {Updater.CurrentBuild} を使っています。"), form.Icon);
                    }
                    return;
                }
                pendingUpdate = (latest, await Updater.Download(latest).ConfigureAwait(true));
            }
            // Never interrupt a stream without asking. If the user has closed it, restarting would display it again
            bool gameDismissed = dismissedWindows.Any(w => PInvoke.IsWindow(w));
            bool mustWait = quiet
                ? form.Controller.IsStreaming || (!form.Visible && gameDismissed) || (form.Visible && !canCloseSettings)
                : form.Controller.IsStreaming && !await ConfirmInterruption().ConfigureAwait(true);
            if (mustWait || form.IsDisposed)
            {
                updateTimer.Interval = UPDATE_RETRY_MS;
                return;
            }
            // Nothing can happen between these two steps. The old files are only restored if the restart fails
            Updater.Apply(pendingUpdate.Value.Build, pendingUpdate.Value.Zip, Application.ExecutablePath);
            form.Restart();
        }
        catch (Exception e)
        {
            Logger.Log("Update failed:");
            Logger.Log(e);
            // GitHub also answers 404 for temporary problems, the token must not be lost then
            bool tokenRejected = Updater.HasToken && e.Message.Contains("401");
            if (tokenRejected)
            {
                // It has expired or it was deleted
                Updater.ForgetToken();
            }
            if (!quiet || tokenRejected)
            {
                string help = tokenRejected ? Language.Pick("The key for test builds is not valid anymore. From now on, Catio uses the public releases.", "テスト版を受け取る鍵が使えなくなりました。これからは公開版で更新します。") : e.Message;
                string title = Language.Pick("Could not update Catio", "Catioを更新できませんでした");
                if (quiet)
                {
                    Toast.Display(form.Icon, 5000, title, help, warning: true);
                }
                else
                {
                    NoticeForm.Display(title, help, form.Icon);
                }
            }
        }
        finally
        {
            updating = false;
        }
    }

    // This needs an answer, so it must not disappear by itself
    private Task<bool> ConfirmInterruption()
    {
        return NoticeForm.Ask(
            Language.Pick("Catio update", "Catioの更新"),
            Language.Pick("A new version is available. Change to it now?\nThe stream window will close for a moment, so you will have to share it in Discord again.\n\nIf you select \"Later\", Catio is updated after the game ends.", "新しい版があります。今すぐ切り替えますか？\n配信用画面がいったん閉じるので、Discordの画面共有はやり直しになります。\n\n「あとで」を選ぶと、ゲームが終わってから自動で切り替わります。"),
            form.Icon,
            Language.Pick("Update now", "今すぐ切り替える"),
            Language.Pick("Later", "あとで")
        );
    }

    private async Task SearchGame()
    {
        if (!Settings.Default.AutoShowStream || form.Controller.IsStreaming || WatchedGames.All.Count == 0)
        {
            lastCandidate = HWND.Null;
            return;
        }
        try
        {
            List<string> files = GameFiles;
            IReadOnlyList<(HWND, string)> windows = await ThreadLoads.RunInBackground("Game search", () => WindowList.FindWindows(files)).ConfigureAwait(true);
            if (form.IsDisposed || form.Controller.IsStreaming)
            {
                return;
            }
            HWND candidate = FindGameWindow(windows, includeDismissed: false);
            // Wait until the window is found twice, the first windows of a game may be closed immediately
            if (!candidate.IsNull && candidate == lastCandidate)
            {
                lastCandidate = HWND.Null;
                ShowStream(candidate);
                return;
            }
            lastCandidate = candidate;
        }
        catch (Exception e)
        {
            Logger.Log("Failed to search the game, retrying later:");
            Logger.Log(e);
        }
    }

    private void ShowStreamNow()
    {
        if (form.Controller.IsStreaming)
        {
            if (form.Controller.Placement.IsHidden)
            {
                form.Controller.Placement.Peeking = true;
            }
            form.Activate();
            return;
        }
        HWND window = FindGameWindow(WindowList.FindWindows(GameFiles), includeDismissed: true);
        string? name = null;
        if (window.IsNull)
        {
            if (YarnSwitcher.FindOnlyWindow() is not (HWND onlyWindow, string title))
            {
                Toast.Display(form.Icon, 5000, Language.Pick("Select what to stream", "映す画面を選んでください"), Language.Pick("Open the window, left-click this icon and press its ball of yarn.", "画面を開いてから、このアイコンを左クリックして、毛糸玉を押してください。"));
                return;
            }
            (window, name) = (onlyWindow, title);
        }
        _ = dismissedWindows.Remove(window);
        ShowStream(window, name);
    }

    private async Task RefreshLists()
    {
        try
        {
            MenuLists latest = await ThreadLoads.RunInBackground("Menu lists", MenuLists.Load).ConfigureAwait(true);
            if (!menu.IsDisposed && !latest.HasSameItems(lists))
            {
                lists = latest;
                RefreshSubmenus();
            }
        }
        catch (Exception e)
        {
            Logger.Log("Failed to list the windows, displaying the previous ones:");
            Logger.Log(e);
        }
    }

    private void RefreshSubmenus()
    {
        yarn.RefreshBalls(lists.Windows);
        companion.RefreshList(lists.Companions);
        RefreshAudioOutputs();
    }

    internal static void ClearItems(ToolStripMenuItem parent)
    {
        while (parent.DropDownItems.Count > 0)
        {
            parent.DropDownItems[0].Dispose();
        }
    }

    /// <summary>
    /// For the items with a list that are inside of a submenu. Windows Forms doesn't open the list if the mouse goes over
    /// another item of the first menu on its way to the submenu, because it is still waiting for that item.
    /// </summary>
    internal static void OpenOnHover(ToolStripMenuItem item)
    {
        item.MouseHover += (sender, e) =>
        {
            if (item.Enabled && !item.DropDown.Visible)
            {
                item.ShowDropDown();
            }
        };
    }

    internal static string GetShortTitle(string title)
    {
        const int MAX_LENGTH = 50;
        return (title.Length > MAX_LENGTH ? title.Substring(0, MAX_LENGTH) + "…" : title).Replace("&", "&&");
    }

    // For the general edition, where the user chooses the mascot
    private CompanionSelector CreateCompanionSelector()
    {
        return new(
            // Otherwise, the user could never hear the previous one again
            beforeChange: () => Settings.Default.SilenceCat ? RestoreCatOutput() : Task.CompletedTask,
            afterChange: () =>
            {
                silenceCatFailed = false;
                silenceCatAttempts = 0;
                lastCatProcesses = new();
                RestartStreamAudio();
                RefreshMenu();
            },
            setIcon: newIcon =>
            {
                form.Icon = newIcon;
                if (guide != null && !guide.IsDisposed)
                {
                    // The previous icon can't be used anymore
                    guide.Icon = newIcon;
                }
                TrayIcons old = icons;
                icons = new(newIcon);
                icon.Icon = icons.Get(blinking ? TrayIcons.State.Waiting : iconState);
                old.Dispose();
                guide?.Invalidate();
            },
            catIcon: form.Icon
        );
    }

    /// <summary>Called when the user presses a ball of yarn.</summary>
    /// <returns>Whether that window is being streamed now.</returns>
    private bool SwitchTo(HWND window)
    {
        if (form.Controller.StreamedWindow == window)
        {
            return true;
        }
        _ = dismissedWindows.Remove(window);
        blinking = true;
        blinkTimer.Stop();
        icon.Icon = icons.Get(TrayIcons.State.Waiting);
        try
        {
            Stream(window);
        }
        finally
        {
            // Switching may take longer than the blink, so the time starts now
            blinkTimer.Start();
        }
        return form.Controller.StreamedWindow == window;
    }

    private void OpenEyes()
    {
        blinkTimer.Stop();
        blinking = false;
        RefreshStatus();
        icon.Icon = icons.Get(iconState);
    }

    private void Stream(HWND window)
    {
        if (form.Controller.IsStreaming)
        {
            form.Controller.SwitchStreamedWindow(window, GetStreamLocation(window));
            MoveToFirstPlace(window);
            // The audio and the permissions depend on the program
            audioChecks = 0;
        }
        else
        {
            ShowStream(window);
        }
    }

    /// <summary>The window that was being streamed has been closed, or it can't be captured.</summary>
    public void StreamAborted(HWND window)
    {
        if (PInvoke.IsWindow(window))
        {
            // The problem may be temporary, so try it once more. After that, the stream would open and close forever
            if (window == lastAborted && timeSinceAborted.ElapsedMilliseconds < ABORTED_AGAIN_MS)
            {
                _ = dismissedWindows.Add(window);
            }
            lastAborted = window;
            timeSinceAborted.Restart();
        }
        if (yarn.HasSelected)
        {
            // The user was choosing what to stream, so don't display another window automatically
            DismissRunningGames();
            yarn.ForgetSelected();
        }
    }

    public void WarnAboutWindow()
    {
        Toast.Display(form.Icon, 5000, Language.Pick("Could not switch to this window", "この画面には切り替えられませんでした"), Language.Pick("The stream window was closed, so that the wrong picture isn't streamed.", "違う画面を映さないように、配信用画面を閉じました。"), warning: true);
    }

    // The name is null if it is one of the games that start automatically
    private void ShowStream(HWND window, string? name = null)
    {
        yarn.ForgetSelected();
        Logger.EmptyLine();
        Logger.Log($"Game found ({window}), displaying the stream");
        if (!form.Controller.StartStreamForGame(window, GetStreamLocation(window)))
        {
            // Don't show the same error every 2 seconds
            _ = dismissedWindows.Add(window);
            return;
        }
        MoveToFirstPlace(window);
        IReadOnlyList<WatchedGames.Game> games = WatchedGames.All;
        streamedName = name ?? (games.Count > 0 ? games[0].Name : "");
    }

    // Only if it is one of the remembered games
    private static void MoveToFirstPlace(HWND window)
    {
        foreach ((HWND found, string file) in WindowList.FindWindows(GameFiles))
        {
            if (found == window)
            {
                // Move it to the first place
                WatchedGames.Add(file, "");
            }
        }
    }

    // If there are several games, the last one that was streamed is preferred
    private HWND FindGameWindow(IReadOnlyList<(HWND Window, string File)> windows, bool includeDismissed)
    {
        _ = dismissedWindows.RemoveWhere(w => !PInvoke.IsWindow(w));
        return WatchedGames.All
            .Select(game => FindLargestWindow(windows
                .Where(w => game.HasFile(w.File) && (includeDismissed || !dismissedWindows.Contains(w.Window)))
                .Select(w => w.Window)))
            .FirstOrDefault(window => !window.IsNull);
    }

    private static HWND FindLargestWindow(IEnumerable<HWND> windows)
    {
        HWND best = HWND.Null;
        int bestArea = 0;
        foreach (HWND window in windows)
        {
            if (PInvoke.IsIconic(window) || !PInvoke.GetClientRect(window, out RECT size))
            {
                continue;
            }
            int area = size.Width * size.Height;
            if (size.Width >= MenuLists.MIN_WIDTH && size.Height >= MenuLists.MIN_HEIGHT && area > bestArea)
            {
                best = window;
                bestArea = area;
            }
        }
        return best;
    }

    // Top-left corner of a monitor where the game is not displayed. Null if there is only one monitor
    private static Point? GetStreamLocation(HWND game)
    {
        Screen gameScreen = Screen.FromHandle(game);
        return Screen.AllScreens.FirstOrDefault(s => s.DeviceName != gameScreen.DeviceName)?.WorkingArea.Location;
    }

    private void SetLanguage(string language)
    {
        Settings.Default.Language = language;
        RefreshTexts();
        RefreshMenu();
        if (guide != null && !guide.IsDisposed)
        {
            guide.RefreshPage();
        }
    }

    // The texts that don't depend on anything else
    private void RefreshTexts()
    {
        autoShowItem.Text = Language.Pick("Open the stream window when an \"automatic\" window starts", "「自動」にした画面を開いたら、自動で映す");
        startWithWindowsItem.Text = Language.Pick("Start Catio with Windows", "PCと一緒にCatioも起動する");
        gpuItem.Text = Language.Pick("Fix a wrong picture (uses more CPU)", "映像が乱れるときの対策を使う（少し重くなります）");
        yarn.RefreshTexts();
        companion.RefreshTexts();
        hideItem.Text = Language.Pick("Hide the stream window behind the game", "配信用画面をゲームの後ろに隠す");
        peekItem.Text = Language.Pick("Show the hidden stream window for now", "隠した配信用画面を今だけ見る");
        cursorItem.Text = Language.Pick("Also show the arrow of Windows in the stream", "Windowsの矢印カーソルも映す");
        audioTable.RefreshTexts();
        audioOutputItem.Text = Language.Pick("Stream audio output", "配信用の音の出力先");
        audioReportItem.Text = Language.Pick("Check the picture and the audio (15 seconds)", "映像と音の状態を調べる（15秒）");
        guideItem.Text = Language.Pick("Getting started...", "はじめ方を見る...");
        clicksHelpItem.Text = Language.Pick($"The {Words.Cat} doesn't react to clicks on the game...", $"ゲーム上で{Words.Cat}がクリックに反応しないとき...");
        aboutItem.Text = Language.Pick("License and authors", "ライセンスと作者");
        tipItem.Text = Language.Pick("Support Catio with a tip (Ko-fi)", "チップで応援する（Ko-fi）");
        sponsorItem.Text = Language.Pick("Support the development (GitHub Sponsors)", "開発を応援する（GitHub Sponsors）");
        exitItem.Text = Language.Pick("Exit Catio", "Catioを終了");
        audioMenu.Text = Language.Pick("Audio", "音");
        displayMenu.Text = Language.Pick("Display", "表示");
        startMenu.Text = Language.Pick("Automatic start", "自動起動");
        helpMenu.Text = Language.Pick("Help", "困ったとき");
        qualityTable.RefreshTexts();
    }

    private void RefreshMenu()
    {
        RefreshOptions();
        string build = Updater.CurrentBuild?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?";
        aboutMenu.Text = Language.Pick($"About Catio (build {build})", $"Catioについて（build {build}）");
        // Builds that were not published have no number, so they never update themselves
        updateItem.Visible = Updater.CurrentBuild != null;
        updateItem.Text = Language.Pick("Check for updates now", "今すぐ更新を確認");
        RefreshSubmenus();
    }

    // Doesn't change the lists, because they may be open
    private void RefreshOptions()
    {
        bool streaming = form.Controller.IsStreaming;
        gpuItem.Checked = !Settings.Default.GpuDisplay;
        companion.RefreshTexts();
        yarn.RefreshChecks();
        hideItem.Checked = Settings.Default.HideStreamWindow;
        peekItem.Enabled = streaming && form.Controller.Placement.IsHidden;
        peekItem.Checked = peekItem.Enabled && form.Controller.Placement.Peeking;
        cursorItem.Checked = Settings.Default.CaptureCursor;
        audioTable.RefreshChecks();
        RefreshVolume();
        qualityTable.RefreshChecks();
        qualityItem.Text = Language.Pick("Quality: ", "画質: ") + QualityTable.Current;
        englishItem.Checked = !Language.IsJapanese;
        japaneseItem.Checked = Language.IsJapanese;
        autoShowItem.Checked = Settings.Default.AutoShowStream;
        startWithWindowsItem.Checked = StartWithWindows.Enabled;
        startItem.Text = streaming ? Language.Pick("Close the stream window", "配信用画面を閉じる")
            : YarnSwitcher.HasAny ? Language.Pick("Open the stream window", "配信用画面を出す")
            : Language.Pick("Getting started...", "はじめ方を見る...");
        RefreshStatus();
    }

    private bool AreVolumesVisible => menu.Visible || guide?.ShowsVolumes == true;

    private void RefreshVolume()
    {
        bool streaming = form.Controller.IsStreaming;
        audioTable.RefreshVolumes(streaming ? form.Controller.GameVolume : null, streaming ? form.Controller.CatVolume : null);
    }

    private void RefreshStatus()
    {
        streamedName = form.Controller.IsStreaming ? streamedName : "";
        (string status, TrayIcons.State state) = form.Controller.IsStreaming ? (Language.Pick("● Stream window is open: ", "● 配信用画面を生成中: ") + GameName, TrayIcons.State.Streaming)
            : !YarnSwitcher.HasAny ? (Language.Pick("The balls of yarn are empty", "毛糸玉に画面が登録されていません"), TrayIcons.State.Stopped)
            // The user stopped the stream and the game is still open, so it doesn't start again automatically
            : dismissedWindows.Any(w => PInvoke.IsWindow(w)) ? (Language.Pick("Stopped (the game is running)", "停止中（ゲームは起動しています）"), TrayIcons.State.Stopped)
            : Settings.Default.AutoShowStream && WatchedGames.All.Count > 0 ? (Language.Pick("Waiting for " + GameName, "待機中: " + GameName + "の起動を待っています"), TrayIcons.State.Waiting)
            : (Language.Pick("Stopped", "停止中"), TrayIcons.State.Stopped);
        statusItem.Text = status.Replace("&", "&&");

        (string Text, Action? Solve)? problem = FindProblem();
        if (problem != null)
        {
            state = TrayIcons.State.Problem;
        }
        if (state != iconState)
        {
            iconState = state;
            if (!blinking)
            {
                icon.Icon = icons.Get(state);
            }
        }

        if (menu.Visible)
        {
            // The items would move while the user is trying to click them
            return;
        }
        problemItem.Visible = problem != null;
        problemItem.Text = "⚠ " + problem?.Text;
        solveProblem = problem?.Solve;
        pendingUpdateItem.Visible = pendingUpdate != null;
        pendingUpdateItem.Text = Language.Pick($"New version: build {pendingUpdate?.Build.Number} (click to update now)", $"新しい版があります: build {pendingUpdate?.Build.Number}（押すと今すぐ切り替え）");
    }

    /// <summary>The most important reason why the stream isn't complete. Null if everything is fine.</summary>
    private (string Text, Action? Solve)? FindProblem()
    {
        if (!Companion.IsSelected)
        {
            return (Language.Pick("No mascot is selected (click to select)", "マスコットが選ばれていません（クリックで選ぶ）"), companion.ShowPicker);
        }
        if (form.Controller.IsStreaming)
        {
            if (timeSinceAudioCheck.IsRunning && lastCatProcesses.Count == 0)
            {
                return (Language.Pick($"{Companion.Name} is not running", $"{Companion.Name}が起動していません"), null);
            }
            if (CatOverlay.IsExcluded)
            {
                return (Language.Pick($"The {Words.Cat} is not visible (click to fix)", $"{Words.Cat}が映りません（クリックで直し方）"), ShowScreenshotsHelp);
            }
        }
        if (form.Controller.IsStreaming && catMissesClicks && !Settings.Default.IgnoreMissedClicks)
        {
            return (Language.Pick($"The {Words.Cat} may not react to clicks on the game (click to fix)", $"ゲーム上のクリックに{Words.Cat}が反応しないかもしれません（クリックで直し方）"), ShowClicksHelp);
        }
        if (GetAudioProblem() is string audioProblem)
        {
            return (audioProblem + Language.Pick(" (click to fix)", "（クリックで直し方）"), ShowAudioHelp);
        }
        if (AudioOutput.SilencedProgram is string program && Settings.Default.SilenceCat)
        {
            return (Language.Pick($"You can't hear {program} (click to fix)", $"{program}の音が聞こえません（クリックで直し方）"), () => ShowSilencedHelp(program));
        }
        if (silenceCatFailed && Settings.Default.SilenceCat)
        {
            return (Language.Pick($"You can hear the {Words.Cat} (click to fix)", $"{Words.Cat}の音が自分に聞こえています（クリックで直し方）"), ShowMixerHelp);
        }
        return null;
    }

    private static string? GetAudioProblem()
    {
        return AudioOutput.Problem switch
        {
            AudioOutput.AudioProblem.NoDevice when Settings.Default.SilenceCat => Language.Pick($"No stream audio, and you can hear the {Words.Cat}", $"配信に音が入らず、{Words.Cat}の音は自分に聞こえます"),
            AudioOutput.AudioProblem.NoDevice => Language.Pick("The stream has no audio", "配信に音が入りません"),
            AudioOutput.AudioProblem.Audible => Language.Pick("You can hear the stream audio too", "配信用の音が、自分にも聞こえます"),
            AudioOutput.AudioProblem.EverythingSilenced => Language.Pick("Windows plays all the audio on VB-CABLE, so you can't hear it", "Windowsの音がVB-CABLEに出ていて、自分に聞こえません"),
            AudioOutput.AudioProblem.CatAudible => Language.Pick($"You can hear the {Words.Cat} too", $"{Words.Cat}の音が、自分にも聞こえます"),
            _ => null,
        };
    }

    private async void ShowClicksHelp()
    {
        bool warned = catMissesClicks && !Settings.Default.IgnoreMissedClicks;
        bool ignore = await NoticeForm.Ask(
            Language.Pick($"If the {Words.Cat} doesn't react to clicks on the game", $"ゲーム上で{Words.Cat}がクリックに反応しないとき"),
            Language.Pick(
                $"If the game runs as administrator, {Companion.Name} doesn't receive the clicks on the game when it was started normally. Start {Companion.Name} as administrator too.\n\n"
                    + $"1. Exit {Companion.Name} from its icon at the bottom right of the screen\n2. Right-click the shortcut of {Companion.Name} and select \"Run as administrator\"\n\n"
                    + "To always do this, open \"Properties\" > \"Compatibility\" of the shortcut and turn on \"Run this program as an administrator\".\n\n"
                    + $"{Companion.Name} may not run as administrator when it starts together with Windows. In that case, start it again. Updating {Companion.Name} may also undo this option.",
                $"ゲームが管理者として動いていると、普通に起動した{Companion.Name}には、ゲーム上のクリックが届きません。{Companion.Name}も管理者として起動すると直ります。\n\n"
                    + $"1. {Companion.Name}を、画面右下のアイコンから終了する\n2. {Companion.Name}のショートカットを右クリックして「管理者として実行」を選ぶ\n\n"
                    + "次からも自動でそうするには、ショートカットの「プロパティ」→「互換性」で「管理者としてこのプログラムを実行する」をオンにします。\n\n"
                    + $"Windowsと同時に起動した{Companion.Name}は、管理者にならないことがあります。そのときは、起動し直してください。{Companion.Name}を更新したあとも、設定が外れることがあります。"
            ),
            form.Icon,
            warned ? Language.Pick($"The {Words.Cat} reacts, don't warn me again", $"{Words.Cat}は反応しているので、もう知らせない") : null,
            Language.Pick("Close", "閉じる")
        ).ConfigureAwait(true);
        if (ignore)
        {
            Settings.Default.IgnoreMissedClicks = true;
            RefreshStatus();
        }
    }

    private async Task CheckPermissions()
    {
        // The set is replaced when it changes
        (uint Game, HashSet<uint> Cat) current = (form.Controller.GameProcessId, lastCatProcesses);
        if (current == checkedPermissions)
        {
            return;
        }
        checkedPermissions = current;
        if (Edition.IsGeneral)
        {
            // Most of the mascots don't need the clicks on the game, so it would be a false alarm. The help is in the menu
            return;
        }
        catMissesClicks = await Task.Run(() => Elevation.MissesClicks(current.Cat, current.Game)).ConfigureAwait(true);
        if (catMissesClicks && !clicksWarningShown && !Settings.Default.IgnoreMissedClicks)
        {
            Toast.Display(form.Icon, 10_000, Language.Pick($"The {Words.Cat} may not react to clicks on the game", $"ゲーム上のクリックに{Words.Cat}が反応しないかもしれません"), Language.Pick($"If it doesn't, restart {Companion.Name} as administrator. Right-click the Catio icon and select the red text to see the steps.", $"反応しないときは、{Companion.Name}を管理者として起動し直してください。Catioのアイコンを右クリックして、赤い字を選ぶと手順が出ます。"), warning: true);
        }
        clicksWarningShown = catMissesClicks;
    }

    private void ShowScreenshotsHelp()
    {
        CompanionSelector.ShowScreenshotsHelp(form.Icon);
    }

    private async void ShowAudioHelp()
    {
        // It may have been solved in the meantime, for example by installing the virtual cable
        await Task.Run(AudioOutput.CheckProblem).ConfigureAwait(true);
        string title = Language.Pick($"Stream audio and {Words.Cat} audio", $"配信の音と{Words.Cat}の音");
        if (GetAudioProblem() is not string problem)
        {
            NoticeForm.Display(title, Language.Pick("There is no problem now. Catio has found an output for the stream audio.", "今は問題ありません。配信用の音の出力先が見つかっています。"), form.Icon);
        }
        else if (AudioOutput.Problem == AudioOutput.AudioProblem.EverythingSilenced)
        {
            if (await NoticeForm.Ask(
                title,
                Language.Pick(
                    problem + ".\n\nThis can happen after installing VB-CABLE. Open \"System\" > \"Sound\" in the settings of Windows, and select your headphones or speakers as the output device. Leave Catio as it is, it will still find VB-CABLE.",
                    problem + "。\n\nVB-CABLEを入れたあとに、こうなることがあります。Windowsの設定の「システム」→「サウンド」で、出力先をいつものヘッドホンやスピーカーに戻してください。Catioの設定は、そのままで大丈夫です。"
                ),
                form.Icon,
                Language.Pick("Open the sound settings", "サウンドの設定を開く"),
                Language.Pick("Close", "閉じる")
            ).ConfigureAwait(true))
            {
                WebPage.Open("ms-settings:sound");
            }
        }
        else if (AudioOutput.HasCable)
        {
            if (await NoticeForm.Ask(
                title,
                Language.Pick(
                    problem + ".\n\nThe cause is the selected \"Stream audio output\". VB-CABLE is installed, so selecting \"Automatic\" fixes it.",
                    problem + "。\n\n原因は、今選んでいる「配信用の音の出力先」です。VB-CABLEが入っているので、「自動」に変えると直ります。"
                ),
                form.Icon,
                Language.Pick("Select \"Automatic\"", "「自動」に変える"),
                Language.Pick("Not now", "今はしない")
            ).ConfigureAwait(true))
            {
                SelectAudioOutput(AudioOutput.AUTOMATIC);
            }
        }
        else if (await NoticeForm.Ask(
            title,
            Language.Pick(
                problem + ".\n\nCatio needs an audio output that you don't hear. If you install VB-CABLE, which is free, Catio uses it automatically.\n\n"
                    + "1. Download it from the official page and extract the zip file\n2. Right-click VBCABLE_Setup_x64.exe and run it as administrator\n3. Restart the PC\n4. If the audio output of Windows has changed to \"CABLE Input\", select your usual device again\n\n"
                    + "If you don't want to install it, open \"Audio\" > \"Stream audio output\" in the menu and select a monitor that you don't use for listening.",
                problem + "。\n\n自分に聞こえない音の出力先が必要です。無料の「VB-CABLE」を入れると、Catioが自動で使います。\n\n"
                    + "1. 公式ページからダウンロードして、zipを展開する\n2. VBCABLE_Setup_x64.exeを右クリックして、管理者として実行する\n3. PCを再起動する\n4. Windowsの音の出力先が「CABLE Input」に変わっていたら、いつもの機器に戻す\n\n"
                    + "入れたくないときは、メニューの「音」→「配信用の音の出力先」で、音を聞いていないモニターを選んでください。"
            ),
            form.Icon,
            Language.Pick("Open the official VB-CABLE page", "VB-CABLEの公式ページを開く"),
            Language.Pick("Close", "閉じる")
        ).ConfigureAwait(true))
        {
            AudioOutput.OpenCablePage();
        }
    }

    private void ShowMixerHelp()
    {
        NoticeForm.Display(
            Language.Pick($"If you can hear the {Words.Cat}", $"{Words.Cat}の音が自分に聞こえるとき"),
            Language.Pick($"Catio could not change the output device of the {Words.Cat}.\n\nOpen \"System\" > \"Sound\" > \"Volume mixer\" in the settings of Windows, and select the same output device for {Words.AudioProgram} as in \"Stream audio output\".", $"{Words.Cat}の音の出力先を、Catioから変えられませんでした。\n\nWindowsの設定の「システム」→「サウンド」→「音量ミキサー」で、{Words.AudioProgram}の出力先を「配信用の音の出力先」と同じ機器にしてください。"),
            form.Icon
        );
    }

    private void ShowSilencedHelp(string program)
    {
        NoticeForm.Display(
            Language.Pick("If you can't hear another program", "別のアプリの音が聞こえないとき"),
            Language.Pick(
                $"{program} and {Companion.Name} play their audio with the same part of Windows (WebView2). Catio silences the {Words.Cat} for you, and Windows does the same to {program}.\n\n"
                    + $"Do one of these:\n- In the settings of {program}, select your headphones or speakers instead of the default device\n- In the \"Audio\" menu, turn on the box in the \"{Words.CapitalCat}\" row under \"You\". You will also hear the {Words.Cat}\n- Exit Catio while you use {program}\n\n"
                    + "You may have to restart that program.",
                $"{program}と{Companion.Name}は、Windowsの同じ部品（WebView2）で音を出しています。Catioが{Words.Cat}の音を聞こえなくすると、{program}の音も一緒に聞こえなくなることがあります。\n\n"
                    + $"次のどれかで直ります。\n・{program}の設定で、音の出力先を「既定」ではなく、いつものヘッドホンやスピーカーにする\n・Catioのメニューの「音」で、「{Words.Cat}」の「自分」をオンにする（{Words.Cat}の音も聞こえます）\n・{program}を使う間は、Catioを終了する\n\n"
                    + "そのアプリの再起動が必要なことがあります。"
            ),
            form.Icon
        );
    }

    /// <summary>Must be called before exiting, but not before restarting: the cat must not be heard for a moment.</summary>
    public static void ReleaseCat()
    {
        const int TIMEOUT_MS = 1000;
        if (!Settings.Default.SilenceCat)
        {
            return;
        }
        // Windows may not answer about the audio, but the program must be closed anyway
        Task release = Task.Run(() =>
        {
            try
            {
                CatAudioRouter.Release();
            }
            catch (Exception e)
            {
                Logger.Log("Failed to restore the output device of the cat:");
                Logger.Log(e);
            }
        });
        if (!release.Wait(TIMEOUT_MS))
        {
            Logger.Log("Windows is not answering, the output device of the cat was not restored");
        }
    }

    private void WarnIfCatIsExcluded()
    {
        if (CatOverlay.IsExcluded && !excludedWarningShown)
        {
            Toast.Display(form.Icon, 10_000, Language.Pick($"The {Words.Cat} is not in the stream", $"{Words.Cat}が配信に映っていません"), Edition.IsGeneral
                ? Language.Pick($"{Companion.Name} doesn't allow capturing it. Check its settings.", $"{Companion.Name}が、画面の取り込みを許可していません。設定を確認してください。")
                : Language.Pick($"Turn on \"Show in screenshots\" in the settings of {Companion.Name}.", $"{Companion.Name}の設定で「Show in screenshots」をオンにしてください。"), warning: true);
        }
        excludedWarningShown = CatOverlay.IsExcluded;
    }

    // Windows sometimes forgets the output device of the usual mascot, and the user starts to hear it
    private async Task SilenceCat()
    {
        if (form.Controller.IsStreaming != wasStreaming)
        {
            // Try again if something failed
            wasStreaming = form.Controller.IsStreaming;
            silenceCatFailed = false;
            silenceCatAttempts = 0;
            audioChecks = 0;
            outputWarningShown = false;
        }
        if (form.Controller.IsStreaming)
        {
            form.Controller.Placement.Update();
            WarnIfCatIsExcluded();
        }
        if (checkingAudio)
        {
            return;
        }
        checkingAudio = true;
        try
        {
            if (!await NeedsAudioCheck().ConfigureAwait(true) || form.IsDisposed)
            {
                return;
            }
            if (form.Controller.IsStreaming)
            {
                await CheckPermissions().ConfigureAwait(true);
                WarnIfAudioProblem();
                form.Controller.UpdateAppAudio();
            }
            else
            {
                // The user must not hear the cat without a stream either, so the monitor remains muted
                await ThreadLoads.RunInBackground("Output check", () =>
                {
                    SilentMonitor.Update();
                    AudioOutput.CheckProblem();
                }).ConfigureAwait(true);
            }
            if (!Settings.Default.SilenceCat || silenceCatFailed)
            {
                return;
            }
            bool moved = await ThreadLoads.RunInBackground(
                ThreadLoads.CAT_AUDIO_CHECK,
                () => Settings.Default.SilenceCat && AudioOutput.FindCatDevice() is string device && CatAudioRouter.Route(device)
            ).ConfigureAwait(true);
            if (moved)
            {
                audioChecks = 0;
            }
            silenceCatAttempts = moved ? silenceCatAttempts + 1 : 0;
            if (silenceCatAttempts >= MAX_SILENCE_ATTEMPTS)
            {
                throw new InvalidOperationException("The audio of the cat is still being played on another device");
            }
        }
        catch (Exception e)
        {
            // Don't show the same error every 2 seconds
            silenceCatFailed = true;
            Logger.Log("Failed to change the output device of the cat:");
            Logger.Log(e);
            Toast.Display(form.Icon, 5000, Language.Pick($"Could not change the output device of the {Words.Cat}", $"{Words.Cat}の音の出力先を変えられませんでした"), Language.Pick($"In the volume mixer, select the same output device for {Words.AudioProgram} as in \"Stream audio output\".", $"音量ミキサーで、{Words.AudioProgram}の出力先を「配信用の音の出力先」と同じ機器にしてください。"), warning: true);
        }
        finally
        {
            checkingAudio = false;
        }
    }

    // The result of the previous check
    private void WarnIfAudioProblem()
    {
        if (GetAudioProblem() is string problem && !outputWarningShown)
        {
            outputWarningShown = true;
            Toast.Display(form.Icon, 10_000, problem, Language.Pick("Right-click the Catio icon and select the red text to see how to fix it.", "Catioのアイコンを右クリックして、赤い字を選ぶと直し方が出ます。"), warning: true);
        }
    }

    // Asking Windows for the programs that play audio uses the processor. Do it often only while something is changing:
    // when the stream or the cat starts, and after changing the settings
    private async Task<bool> NeedsAudioCheck()
    {
        HashSet<uint> cat = await ThreadLoads.RunInBackground(ThreadLoads.CAT_SEARCH, Companion.FindProcesses).ConfigureAwait(true);
        if (Companion.SelectSuccessor() && !form.IsDisposed)
        {
            RefreshOptions();
            _ = companion.LoadIcon();
        }
        if (!cat.SetEquals(lastCatProcesses))
        {
            lastCatProcesses = cat;
            companion.SetCatConnected(cat.Count > 0);
            audioChecks = 0;
            // The error may have happened because the cat was being closed
            silenceCatFailed = false;
            silenceCatAttempts = 0;
        }
        if (audioChecks >= FREQUENT_AUDIO_CHECKS && timeSinceAudioCheck.ElapsedMilliseconds < AUDIO_CHECK_INTERVAL_MS)
        {
            return false;
        }
        audioChecks++;
        timeSinceAudioCheck.Restart();
        return true;
    }

    private void RestartStreamAudio()
    {
        // Something may be missing now, or not be needed anymore
        audioChecks = 0;
        outputWarningShown = false;
        form.Controller.RestartAudio();
        RefreshOptions();
    }

    private async Task ToggleSilenceCat()
    {
        Settings.Default.SilenceCat = !Settings.Default.SilenceCat;
        silenceCatFailed = false;
        silenceCatAttempts = 0;
        audioChecks = 0;
        RefreshOptions();
        if (!Settings.Default.SilenceCat)
        {
            await RestoreCatOutput().ConfigureAwait(true);
        }
        else if (Companion.IsSharedHost)
        {
            string host = Companion.ProcessName;
            NoticeForm.Display(
                Language.Pick("Audio of the mascot", "マスコットの音"),
                Language.Pick(
                    $"Windows remembers this for all the programs that run with \"{host}\". If you can't hear another one, turn on the box in the \"Mascot\" row under \"You\" again.",
                    $"Windowsは、「{host}」で動くアプリ全部に、この設定を使います。ほかのアプリの音も聞こえなくなったら、「マスコット」の「自分」をオンに戻してください。"
                ),
                form.Icon
            );
        }
    }

    private static async Task RestoreCatOutput()
    {
        try
        {
            await Task.Run(CatAudioRouter.Reset).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            Logger.Log("Failed to reset the output device of the cat:");
            Logger.Log(e);
        }
    }

    private async Task ShowAudioReport()
    {
        const int MEASURE_MS = 8000;
        const int LISTEN_MS = 6000;
        if (reporting)
        {
            // Several at the same time would measure each other
            return;
        }
        reporting = true;
        Toast.Display(form.Icon, LISTEN_MS, Language.Pick("Checking the picture and the audio for 15 seconds", "15秒間、映像と音を調べます"), Language.Pick("Click inside the game a few times in the meantime.", "その間に、ゲームの中を何度かクリックしてください。"));
        // The report itself also uses the processor
        string video = StatusReport.Picture;
        string loads = await Task.Run(() => ThreadLoads.Measure(MEASURE_MS)).ConfigureAwait(true);
        // Discard the volume that has been measured until now
        _ = form.Controller.DescribeAppAudio();
        string report;
        try
        {
            report = await Task.Run(() => AudioReport.Create(LISTEN_MS)).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            Logger.Log(e);
            report = e.Message;
        }
        report = $"■ Catio build {BuildInfo.BUILD_ID}\n"
            + Language.Pick("■ Picture: ", "■ 映像: ") + video
            + Language.Pick("\n  - CPU: ", "\n  - CPUの内訳: ") + loads
            + (AudioScan.HasFailed ? Language.Pick("\n  - Audio check: fallback method", "\n  - 音の見張り: 予備の方法") : "")
            + Language.Pick("\n  - Memory: ", "\n  - メモリ: ") + StatusReport.GetMemory()
            + Language.Pick("\n  - Permissions: ", "\n  - 権限: ") + StatusReport.DescribePermissions(form.Controller.IsStreaming ? form.Controller.GameProcessId : null, lastCatProcesses)
            + Language.Pick("\n■ Audio that Catio adds to the stream\n", "\n■ Catioが配信に入れている音\n")
            + form.Controller.DescribeAppAudio() + "\n" + report;
        Logger.Log("Audio report:\n" + report);
        reporting = false;
        if (!form.IsDisposed)
        {
            NoticeForm.Display(Language.Pick("Picture and audio status", "映像と音の状態"), report, form.Icon);
        }
    }

    private void RefreshAudioOutputs()
    {
        ClearItems(audioOutputItem);
        bool hasCable = lists.AudioDevices.Any(d => AudioOutput.IsAutomaticDevice(d.Name));
        AddAudioOutput(AudioOutput.AUTOMATIC, hasCable ? Language.Pick("Automatic (uses VB-CABLE)", "自動（VB-CABLEを使う）") : Language.Pick("Automatic (VB-CABLE is not installed)", "自動（VB-CABLEが入っていません）"));
        foreach (MenuLists.AudioDevice device in lists.AudioDevices.OrderByDescending(d => AudioScan.IsMonitor(d.Id)))
        {
            if (AudioScan.IsMonitor(device.Id))
            {
                AddAudioOutput(SilentMonitor.GetSelection(device.Id), device.Name + Language.Pick(" (muted by Catio)", "（Catioが無音にして使う）"));
            }
            else if (AppAudio.IsVirtualCable(device.Name))
            {
                if (AudioOutput.SelectedId == device.Id || !(AudioOutput.IsAutomaticDevice(device.Name) || AudioOutput.IsUnusable(device.Name)))
                {
                    AddAudioOutput(device.Id, device.Name);
                }
            }
            else
            {
                AddAudioOutput(device.Id, device.Name + Language.Pick(" (only if you don't listen to it)", "（普段聞いていない機器のときだけ）"));
            }
        }
        if (!hasCable)
        {
            ToolStripMenuItem cableItem = new(Language.Pick("Open the official VB-CABLE page...", "VB-CABLEの公式ページを開く..."));
            cableItem.Click += (sender, e) => AudioOutput.OpenCablePage();
            _ = audioOutputItem.DropDownItems.Add(new ToolStripSeparator());
            _ = audioOutputItem.DropDownItems.Add(cableItem);
        }
    }

    private void AddAudioOutput(string id, string name)
    {
        ToolStripMenuItem item = new(name) { Checked = AudioOutput.SelectedId == id };
        item.Click += (sender, e) => SelectAudioOutput(id);
        _ = audioOutputItem.DropDownItems.Add(item);
    }

    private void SelectAudioOutput(string id)
    {
        AudioOutput.SelectedId = id;
        // The cat must be moved to the new device
        silenceCatFailed = false;
        silenceCatAttempts = 0;
        audioChecks = 0;
        outputWarningShown = false;
        timeSinceAudioCheck.Reset();
        form.Controller.RestartAudio();
    }
}
