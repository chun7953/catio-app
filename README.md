# Catio

<p align="center"><img alt="Catio" src="DiscordAudioStream/resources/imgs/icon-128.png" width="110"></p>

**[日本語](README.ja.md)**

Show the desktop mascot that follows your mouse in your game streams on Discord or OBS.

Most mascots are drawn in a separate window, so they are missing when you share only the game window. Catio puts the game and the mascot together in one window that you can share. Nothing else on your screen is included.

> [!IMPORTANT]
> Catio is an **unofficial** tool. It is not made or supported by the author of any mascot, and it doesn't include any mascot. You need your own, and you should check that its terms allow you to show it in a stream.

## What you need

- Windows 11
- A mascot app that follows the mouse. Mascots that walk freely around the screen are not supported.
- To have audio in the stream: [VB-CABLE](https://vb-audio.com/Cable/) (free), or a monitor with an audio output that you don't listen to. The picture works without it.

## Which mascots work

A mascot must meet both conditions. Not every mascot has been tested.

- It appears next to the mouse cursor, in a window with a transparent background.
- It allows screen capture. If a mascot is missing from screenshots, Catio can't show it either. If its settings have an option to allow screenshots or screen capture, turn it on.

The mascot is only in the stream while the mouse cursor is over the game.

## Download

**[Download Catio.exe](https://github.com/chun7953/catio-app/releases/latest/download/Catio.exe)**

Double-click the `Catio.exe` that you downloaded. The first time, it copies itself to its own folder (`%LOCALAPPDATA%\Programs\Catio`) and adds itself to the Start menu, without administrator rights. After that you can delete the downloaded file. From then on, open **Catio** in the Start menu.

The first time, Windows will probably show **"Windows protected your PC"**, because Catio is not signed with a paid certificate. If you downloaded it from this page, select **More info** > **Run anyway**. On PCs where Smart App Control is on, Windows may block Catio completely.

## How to use it

1. Start your mascot app.
2. Double-click `Catio.exe`. The first time, a short guide opens and helps you with the next steps. You can open it again from **Help** > **Getting started...**. After that, Catio has no main window: look for its icon in the notification area, near the clock. It may be behind the **^** arrow.
3. Press **Select** in the guide, or open **Mascot** in the menu of the icon, and choose your mascot.
4. Start your game and left-click the icon. Four balls of yarn roll out.
5. Press an empty ball and select the window of the game. The ball remembers it, and Catio opens its stream window. The next time, just press that ball.
6. In Discord, share your screen and select the **Catio** window. In OBS, add a window capture of **Catio**.

You can assign a different window to each ball, and switch between them during the stream by pressing another ball. You don't need to share the screen again. Pressing the spinning ball closes the stream window.

Catio remembers the balls. If you right-click the icon and turn on **Open the stream window when it starts** for a ball under **Balls of yarn**, the next time you only need to leave Catio running and start the game.

Everything is in the menu of the icon: picture quality (720p 30 fps for Discord, 1080p 60 fps for OBS), audio (a table shows whether you and the stream hear the game and the mascot), automatic start with Windows, and language (**Language / 言語**).

## If your PC slows down

- Turn off **Open the stream window when it starts** for your balls of yarn, and press a ball just before you stream. When you finish, press the spinning ball again to close the stream window. While it's closed, Catio doesn't capture the game.
- Set **Quality** to **For Discord (720p, 30 fps)**.

## If something doesn't work

| Problem | What to do |
| --- | --- |
| The mascot is not in the stream | Check that it is selected in the **Mascot** menu and that the mouse cursor is over the game. If the settings of the mascot have an option to allow screenshots or screen capture, turn it on. A mascot that blocks screen capture and has no such option can't be shown. |
| The stream has no audio | Install VB-CABLE from its [official page](https://vb-audio.com/Cable/) and restart the PC. Catio then uses it automatically. |
| Only the audio of the mascot is missing | In the **Audio** menu, check the box in the **Mascot** row under **Stream**. A mascot that plays its audio with another program or with the sounds of Windows may not be in the stream. |
| You don't want to hear the mascot | In the **Audio** menu, clear the box in the **Mascot** row under **You**. |
| Another app has no sound (for example, Teams) | While Catio mutes the mascot for you, other apps made with the same parts (WebView2, Java, Python...) may be muted too. Check the box in the **Mascot** row under **You**, or select **Exit Catio** while the mascot is running. |
| The mascot disappears while you hold a mouse button | Some games, such as FINAL FANTASY XIV, hide the mouse cursor during a click, and a mascot that follows the cursor may disappear with it. The game does this, so Catio can't change it. |
| The mascot doesn't react to clicks on the game | The game is probably running as administrator. Start the mascot as administrator too. |
| The picture is wrong | Turn on **Help** > **Fix a wrong picture**. It uses more CPU. |

The menu also shows problems in red. Select the red text to see how to fix them.

If that doesn't help, open an [issue](https://github.com/chun7953/catio-app/issues). If Catio closed with an error, attach `CatioGeneral_stack_trace.txt`, which is in `%LOCALAPPDATA%\Programs\Catio`. Please also say which mascot you use. Please don't ask the author of the mascot about Catio.

## Updates and privacy

Catio looks for new versions on GitHub and installs them when you are not playing. If a new version doesn't start, it goes back to the previous one. That is the only thing Catio uses the internet for: it doesn't collect or send any information about you, your games or your streams.

## Uninstall

1. While the mascot is still running, select **Exit Catio**. If Catio was muting the mascot for you, this gives it its normal audio output back. If you delete Catio without doing this, the mascot and other apps made with the same parts may stay silent.
2. In the **Settings** of Windows, open **Apps** > **Installed apps** and uninstall **Catio**.
3. Your settings stay on the PC. To remove them too, delete the folder `%LOCALAPPDATA%\DiscordAudioStream`.

## Support Catio

Catio is free, and every feature works without paying. If you find it useful, you can say thanks for the software in one of these ways:

- [Ko-fi](https://ko-fi.com/chun7953): leave a tip. No GitHub account is needed.
- [GitHub Sponsors](https://github.com/sponsors/chun7953): sponsor its development. A GitHub account is needed.

This supports the developer of Catio, not the author of any mascot.

## Credits and license

Catio is a modified version of [Discord Audio Stream](https://github.com/pol-rivero/DiscordAudioStream) by pol-rivero, which is based on [Quick Screen Recorder](https://github.com/ModuleArt/quick-screen-recorder) by ModuleArt. The changes are listed in [CATIO.md](CATIO.md) (in Japanese).

The license is the [GNU GPL v3](LICENSE), and there is no warranty. The source code of each release is in the tag with the same name. The licenses of the included libraries are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Each mascot belongs to its author. Discord, OBS and VB-CABLE belong to their owners.
