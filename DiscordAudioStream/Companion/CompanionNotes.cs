using System.Drawing;

namespace DiscordAudioStream;

/// <summary>What the user must know about the usual mascot or the mascots, which depend on how each of them is made.</summary>
internal static class CompanionNotes
{
    public static string AudioTitle => Language.Pick($"About the audio of the {Words.Cat}", $"{Words.Cat}の音の注意事項");

    public static void ShowAudio(Icon icon)
    {
        if (!Edition.IsGeneral)
        {
            NoticeForm.Display(
                AudioTitle,
                Language.Pick(
                    "- At first you don't hear the cat, only the stream has its audio. To hear it too, turn on the box in the \"Cat\" row under \"You\", in the \"Audio\" menu.\n\n"
                    + $"- {Companion.Name} plays its audio with WebView2, a part of Windows. While you don't hear the cat, other programs that use it may be silent too. If you can't hear one of them, turn the box on.\n\n"
                    + "Before streaming, make the cat play a sound and look at the \"Last 10 s\" column of the same menu. If it stays at 0%, the audio is not in the stream.",
                    "・最初は、猫の音は配信だけに入り、自分には聞こえません。自分も聞くには、メニューの「音」で、「猫」の「自分」をオンにします。\n\n"
                    + $"・{Companion.Name}は、Windowsの「WebView2」という部品で音を出しています。猫の音を自分に聞こえなくしている間は、同じ部品を使うほかのアプリの音も、聞こえなくなることがあります。そのときは、オンにしてください。\n\n"
                    + "配信の前に猫の音を鳴らして、同じメニューの「直近10秒」を見てください。0%のままなら、配信に音が入っていません。"
                ),
                icon
            );
            return;
        }
        NoticeForm.Display(
            AudioTitle,
            Language.Pick(
                "It depends on how the mascot is made.\n\n"
                + "- At first you also hear the mascot. To hear it only in the stream, turn off the box in the \"Mascot\" row under \"You\", in the \"Audio\" menu.\n\n"
                + "- Doing that may also silence other programs made with the same parts (WebView2, Java, Python...). If you can't hear one of them, turn the box on again.\n\n"
                + "- If the mascot plays its audio with another program or with the sounds of Windows, it may not be in the stream.\n\n"
                + "Before streaming, make the mascot play a sound and look at the \"Last 10 s\" column of the same menu. If it stays at 0%, the audio is not in the stream.",
                "音の扱いは、マスコットの作りによって変わります。\n\n"
                + "・最初は、自分にもマスコットの音が聞こえます。配信だけに入れるには、メニューの「音」で、「マスコット」の「自分」をオフにします。\n\n"
                + "・オフにすると、同じ部品（WebView2、Java、Pythonなど）で動くほかのアプリの音も、聞こえなくなることがあります。そのときは、オンに戻してください。\n\n"
                + "・別のアプリやWindowsの通知音を使って鳴らすマスコットは、配信に音が入らないことがあります。\n\n"
                + "配信の前にマスコットの音を鳴らして、同じメニューの「直近10秒」を見てください。0%のままなら、配信に音が入っていません。"
            ),
            icon
        );
    }

    public static void ShowScreenshots(Icon icon)
    {
        if (!Edition.IsGeneral)
        {
            NoticeForm.Display(
                Language.Pick($"If the {Words.Cat} is not visible", $"{Words.Cat}が映らないとき"),
                Language.Pick($"Turn on \"Show in screenshots\" in the settings of {Companion.Name}.\n\nWhile it is off, Windows doesn't give the picture of the {Words.Cat} to other programs, so it can't be streamed.", $"{Companion.Name}の設定で「Show in screenshots」をオンにしてください。\n\nオフの間は、Windowsが{Words.Cat}の絵をほかのアプリに渡さないので、配信に映せません。"),
                icon
            );
            return;
        }
        NoticeForm.Display(
            Language.Pick("If the mascot is not visible", "マスコットが映らないとき"),
            Language.Pick(
                $"{Companion.Name} doesn't allow other programs to capture it. Look in its settings for an option about screenshots or screen capture, and allow it.\n\nIf there is no such option, it can't be streamed.",
                $"{Companion.Name}が、ほかのアプリに画面を取り込ませない設定になっています。{Companion.Name}の設定に、スクリーンショットや画面の取り込みについての項目があれば、許可してください。\n\nその項目がないアプリは、配信に映せません。"
            ),
            icon
        );
    }
}
