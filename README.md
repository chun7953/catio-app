# Catio

<p align="center"><img alt="Catio" src="DiscordAudioStream/resources/imgs/icon-128.png" width="110"></p>

**[日本語](README.ja.md)**

Catio shows the desktop mascot that follows your mouse in your game streams on Discord or OBS.

Most mascots are in a separate window, so they don't appear when you share only the game window. Catio makes a stream window with both the game and the mascot. Share that window, and your viewers see both. They don't see anything else on your screen.

<p align="center"><img alt="Pressing the Catio icon makes four balls of yarn roll out, and pressing a ball switches to its window" src="docs/yarn-balls.gif" width="640"></p>

Press a ball of yarn to switch what your stream shows. (This animation is a mockup. The real app may look slightly different.)

> [!IMPORTANT]
> Catio is an **unofficial** tool. It is not made or supported by the author of any mascot, and it doesn't come with a mascot. You need your own. Please check that its terms allow you to show it in a stream.

## What you need

- A PC with Windows 11
- A mascot app that follows the mouse (mascots that walk freely around the screen are not supported)
- If you also want audio in the stream: [VB-CABLE](https://vb-audio.com/Cable/), which is free. If your monitor can play audio and you don't listen to it, you can use that monitor instead. For the picture alone, you need neither.

## Which mascots work

Catio can show mascots that meet both of these conditions. Not every mascot has been tested.

- It stays next to the mouse cursor and has a transparent background.
- It appears in screenshots. If it doesn't, look in the settings of the mascot for an option that allows screenshots or screen capture, and turn it on. If there is no such option, Catio can't show the mascot.

The mascot is only in the stream while the mouse cursor is over the game.

## Download

**[Download Catio.exe](https://github.com/chun7953/catio-app/releases/latest/download/Catio.exe)**

1. Download `Catio.exe` with the link above.
2. Double-click the downloaded `Catio.exe`.
3. If Windows shows "Windows protected your PC", select **More info**, then **Run anyway**.

That's all. Catio installs itself and appears in the Start menu automatically. You can now delete the `Catio.exe` that you downloaded. From now on, open **Catio** from the Start menu.

Windows shows the message in step 3 because Catio doesn't have a paid digital signature. Only continue if you downloaded Catio from this page. On PCs where Smart App Control is on, Windows may not let you open Catio.

Catio is installed in `%LOCALAPPDATA%\Programs\Catio`. It doesn't need administrator rights.

## How to use it

### The first time

1. Start your mascot app.
2. Open Catio. The first time, a short guide opens and takes you through the next steps.
3. Press **Select** in the guide and choose your mascot.
4. Start your game, then left-click the Catio icon. Four balls of yarn roll out.
5. Press one of the balls and select the game window that you want to stream. Catio assigns that window to the ball and opens the stream window.
6. In Discord, share your screen and select the **Catio** window. In OBS, add a window capture and select **Catio**.

The Catio icon is at the bottom right of the screen, near the clock. If you don't see it, press the **^** arrow there.

You can open the guide again at any time: right-click the Catio icon and select **Help** > **Getting started...**.

### After that

Just left-click the Catio icon and press the ball that you set up. The balls keep their windows even after you exit Catio.

- **Switch to another window**: you can assign a different window to each ball. Press another ball during the stream, and the picture changes. You don't need to share your screen again.
- **Close the stream window**: press the spinning ball again.
- **Open the stream window automatically**: right-click the Catio icon, open **Balls of yarn**, and turn on **Open the stream window when it starts** for the ball of your game. While Catio is running, it opens the stream window by itself when you start the game.

### Settings

Right-click the Catio icon to open the menu. You can change all of these there:

- **Quality**: choose the size (720p or 1080p) and the smoothness (30 or 60 fps) separately. As a guide, use 720p and 30 fps for Discord, and 1080p and 60 fps for OBS and YouTube.
- **Audio**: whether you hear the game and the mascot, and whether your stream includes them
- **Automatic start**: whether Catio starts together with Windows
- **Language / 言語**: English or Japanese

## If your PC slows down

- Turn off **Open the stream window when it starts**. Press a ball just before you stream, and when you finish, press the spinning ball again to close the stream window. While it is closed, Catio doesn't capture the game.
- Set **Quality** to 720p and 30 fps.

## If something doesn't work

"The menu" is the one that opens when you right-click the Catio icon.

| Problem | What to do |
| --- | --- |
| The mascot is not in the stream | Check that your mascot is selected under **Mascot** in the menu, and that the mouse cursor is over the game. If it still doesn't appear, look in the settings of the mascot for an option that allows screenshots or screen capture, and turn it on. Catio can't show a mascot that blocks screen capture and has no such option. |
| The stream has no audio | Download VB-CABLE from its [official page](https://vb-audio.com/Cable/), install it, and restart the PC. Catio then uses it automatically. |
| You can't hear the PC anymore | Installing VB-CABLE may change the output device of Windows to "CABLE Input". Open **Settings** > **System** > **Sound** in Windows, and select your headphones or speakers again. Leave the settings of Catio as they are. |
| Only the audio of the mascot is missing from the stream | In the table under **Audio** in the menu, check the box for **Mascot** under **Stream**. If a mascot plays its audio through another app or the notification sounds of Windows, it may not be in the stream. |
| You don't want to hear the mascot yourself | In the table under **Audio** in the menu, clear the box for **Mascot** under **You**. |
| You can't hear another app (for example, Teams) | If Catio is set so that you don't hear the mascot, other apps that use the same component as the mascot (WebView2, Java, Python...) may go silent too. In the table under **Audio** in the menu, check the box for **Mascot** under **You**. Or, while the mascot is still running, select **Exit Catio** in the menu. |
| The mascot disappears while you hold a mouse button | Some games, such as FINAL FANTASY XIV, hide the mouse cursor while you hold a button, and the mascot may disappear with it. In FINAL FANTASY XIV, it disappears while you hold the left or right button over the background, but not over the buttons of the game. The game does this, so Catio can't fix it. |
| The mascot doesn't react when you click in the game | Are you running the mascot app as administrator? If the game runs as administrator, the mascot may not react otherwise. If you aren't, exit the mascot app, then right-click it and select **Run as administrator**.<br><br>If it still doesn't react, the mascot app that you started before may still be running, even if you started it again as administrator. Press Ctrl+Shift+Esc to open Task Manager and end the mascot app completely. Then start it again with **Run as administrator**. |
| The picture is wrong | In the menu, open **Display** and turn on **Fix a wrong picture**. It uses a little more CPU. |
| You selected 60 fps, but the stream has fewer | See [If you don't get 60 fps](#if-you-dont-get-60-fps) below. |

When Catio finds a problem, it shows it in red in the menu. If the text says "click to fix", select it to see what to do.

If you still need help, use the **[problem report form](https://github.com/chun7953/catio-app/issues/new?template=2-bug-en.yml)**. You need a GitHub account. Everyone can see what you write there, so please don't include anything personal.

If Catio closed with an error, also attach the file `CatioGeneral_stack_trace.txt` from `%LOCALAPPDATA%\Programs\Catio`. Catio creates this file by itself when there is an error.

Please don't contact the author of the mascot about Catio.

### If you don't get 60 fps

How many frames per second Windows gives to Catio depends on your version of Windows and on the refresh rate of the monitor that shows the game.

| Your PC | What happens when you select 60 fps |
| --- | --- |
| Windows 11 24H2 or later | You get about 60 fps. |
| Windows 11 23H2 or earlier, 60, 120 or 240 Hz monitor | You get about 60 fps. |
| Windows 11 23H2 or earlier, 75 Hz monitor | You get about 38 fps. |
| Windows 11 23H2 or earlier, 144 Hz monitor | You get about 48 fps. |
| Windows 11 23H2 or earlier, 165 Hz monitor | You get about 55 fps. |

The numbers for 23H2 and earlier are calculated estimates.

To get 60 fps on 23H2 or earlier, do one of these:

- Use Windows Update to move to Windows 11 24H2 or later.
- In Windows, open **Settings** > **System** > **Display** > **Advanced display**, and set the refresh rate of the monitor that shows the game to 60 Hz or 120 Hz.

To see your version of Windows, press Windows key + R, type `winver`, and press Enter.

On any PC, if the game itself doesn't run at 60 fps, the stream has the same fps as the game. 30 fps works on any of these PCs.

## Updates and privacy

When there is a new version, Catio downloads it automatically and switches to it while you are not playing. If the new version doesn't start properly, Catio goes back to the previous one by itself.

This is the only time Catio connects to the internet on its own. It doesn't collect or send any information about you, your games or your streams.

## Uninstall

1. While the mascot is still running, right-click the Catio icon and select **Exit Catio**.
2. In Windows, open **Settings** > **Apps** > **Installed apps** and uninstall **Catio**.

If Catio was set so that you don't hear the mascot, it restores the audio in step 1. If you skip that step, the mascot and other apps may stay silent.

Your Catio settings stay on the PC. To remove them too, delete the folder `%LOCALAPPDATA%\DiscordAudioStream`.

## Support Catio

Catio is free, including all of its features. If you like it, you can say thanks for the software in one of these ways:

- [Ko-fi](https://ko-fi.com/chun7953): leave a tip. No GitHub account is needed.
- [GitHub Sponsors](https://github.com/sponsors/chun7953): sponsor its development. A GitHub account is needed.

Your support goes to the developer of Catio, not to the author of any mascot.

## Credits and license

Catio is a modified version of [Discord Audio Stream](https://github.com/pol-rivero/DiscordAudioStream) by pol-rivero, which is based on [Quick Screen Recorder](https://github.com/ModuleArt/quick-screen-recorder) by ModuleArt. The changes are listed in [CATIO.md](CATIO.md) (in Japanese).

The license is the [GNU GPL v3](LICENSE), and there is no warranty. The source code of each version is in the tag with the same name (for example, `build-8`). The licenses of the other software included in Catio are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Each mascot belongs to its author. Discord, OBS and VB-CABLE belong to their owners.
