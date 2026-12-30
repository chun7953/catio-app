# Catio

Discord Audio Stream (https://github.com/pol-rivero/DiscordAudioStream, commit cd6d432) の改造版です。
元の著作権は pol-rivero 氏ほかに帰属し、ライセンスは元と同じ GPL v3 です (LICENSE を参照)。

This is a modified version of Discord Audio Stream, first modified on 2026-12-25 and released under the same license.

## 主な変更点

- ゲームと、マウスについてくるマスコットを別々に取り込み、重ねて1つのウィンドウに映す
- マスコットは、カーソル位置にゲームが見えているときだけ重ねる。アプリは使う人が選ぶ (Companion フォルダ)
- マスコットの更新で exe の名前が変わっても、同じ製品名のものを探して自動で選び直す (Companion/CompanionSuccessor.cs)
- 映す画面を、4つの毛糸玉で切り替える (Yarn フォルダ)
- ゲームとマスコットの音を、各アプリから直接取り込む (AudioCapture フォルダ)
- 操作は通知領域のメニューで行う。元の設定画面と、それだけで使えた機能は取り除いた
- 初めて使う人への案内 (Guide フォルダ)
- 初回に専用のフォルダーへ自分をコピーし、スタートメニューに登録する (Startup/Installation.cs)
- GitHub の最新の Release へ自動で更新する。起動しなければ前の版に戻す (Update フォルダ)
- 画面の言葉は英語と日本語 (Language.cs)
- アプリ名とアイコンを変えた

## ビルドと公開

ビルド: `dotnet build DiscordAudioStream.sln -c Release -p:EnforceCodeStyleInBuild=false`

テスト版: `tools/publish.sh` (コミット済みの内容をビルドし、updates ブランチへ送る)

公開版: Actions タブで Release を実行する。updates ブランチの最新のテスト版を、同じファイルのまま Release にする
