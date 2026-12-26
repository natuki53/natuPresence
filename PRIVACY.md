# natuPresence プライバシーポリシー

最終更新日: 2026 年 12 月 20 日

natuPresence (以下「本ツール」) が扱う情報と、その使い方を説明します。An English version follows the Japanese text.

## 要点

- Discord への表示、VRChat への表示、作業時間の記録は、個別にオンにした機能だけが動きます。
- 制作履歴は、この PC の中だけに保存します。開発者を含む外部には送信しません。
- 開発者が運営するサーバー、利用状況の収集、広告はありません。
- VRChat や Discord のパスワード、トークン、Client Secret は要求も保存もしません。

## Discord に渡す情報

「Discord に表示する」をオンにすると、この PC で起動している Discord アプリに次の情報を渡します。

- 作業の種類、ビルドターゲット、プロジェクト名（表示名が未設定のときはフォルダー名）、経過時間 (新規設定ではオン。項目ごとにオフにできます)
- アバター名、ワールド名、シーン名、選択中のオブジェクト名、Unity と VRChat SDK のバージョン、自分で書いた文章、リンクボタン (既定でオフ。オンにした項目だけ)
- natuPresence の共通 Application ID（独自の ID を設定した場合はその ID）と、Unity のプロセス番号

渡した内容は Discord のプロフィールなどに表示され、Discord の設定に応じて他の人に見えます。Discord に渡した後の扱いには、[Discord のプライバシーポリシー](https://discord.com/privacy) が適用されます。

詳しい作業内容を表示するときは、編集したコンポーネントの種類やシェーダー名から「メニューを設定中」「Poiyomi を調整中」などの表示を選びます。判定に使ったシェーダー名やロック時の識別子は送信しません。

表示をやめると、本ツールは表示の解除を Discord に依頼します。

Unity のスクリプト再読み込み中も表示を保つため、接続を識別する番号、Application ID、最終送信時刻を Unity のセッション内で一時的に引き継ぎます。表示文や Discord からの応答はこの引き継ぎに含めません。

## VRChat に渡す情報

「VRChat に表示する」は初期設定でオフです。オンにすると、同じ PC の VRChat に向けて、選んだタイミングでチャットボックス用の文章を送信します。送信には OSC（UDP、`127.0.0.1:9000`、`/chatbox/input`）を使います。**チャットボックスの内容は周囲の人にも見えます。**

「Presence」の表示言語、表示方法、作業内容、経過時間、公開範囲は Discord と VRChat で共通です。「大まかな作業内容」では作業の詳細を省き、Unity 起動からの経過時間は設定に従います。「カスタム」でも VRChat では自動検知した作業を使います。

VRChat にはプロジェクト、アバター、ワールド、シーン、オブジェクトの名前、自由入力の文章、リンク、ビルドターゲット、Unity と VRChat SDK のバージョンを送りません。

Windows ではチャットの上書きを減らすため、自動送信がオンで送信条件を満たす Unity だけが、前面のウィンドウの実行ファイル名を PC 内で照合します。VRChat が前面にあるときだけ Y・Enter・Esc の押下状態を確認します。Y で自動送信を一時停止し、Enter の 10 秒後に再開します。入力中に Esc で取り消すと、すぐに再開できます。入力中の一時停止は最長 120 秒です。「手動のみ」や「表示しない」のとき、待機中や離席中はこの判定を行いません。

VRChat で入力した本文、キーの履歴、ほかのアプリの名前は保存も送信もしません。Unity がスクリプトを再読み込みするときは、一時停止の状態と期限に加え、重複送信を防ぐために送信時刻と作業の分類をセッション内で一時的に引き継ぎます。表示文やプロジェクト名などの固有名は引き継ぎません。

Discord への表示をオフまたは一時停止にしても VRChat への送信は続きます。「VRChat に表示する」をオフにすると新たな送信を止め、直前の表示は VRChat の設定に従って消えます。

## この PC に保存する情報

いずれかの機能を使うと、プロジェクトごとの設定を適用し、移動や複製を見分けるために、次の情報をこの PC に保存します。Discord や VRChat への表示だけを使う場合も同じです。

- プロジェクトの名前、自分で付けた表示名、種類 (アバター・ワールドなど)
- プロジェクトの場所、識別番号、登録日時

「作業時間を記録する」をオンにすると、さらに次の情報を保存します。

- 作業・離席・処理待ちの時間、作業の種類、ビルドターゲット
- ビルドとアップロードの日時、所要時間、成否

記録のオン・オフにかかわらず、設定の内容と、複数の Unity を調整するための情報 (起動中の Unity のプロセス番号と時刻) を保存します。また、プロジェクトの `UserSettings` フォルダーに、プロジェクトを見分けるための番号を保存します。

キーボードで入力した内容、シーンやアセットの内容、画像、VRChat のアカウント情報、Blueprint ID は保存しません。作業時間の記録で操作の有無を調べるときは、操作した時刻だけを使います。

保存先は次のとおりです。

- Windows: `%LOCALAPPDATA%\natuPresence`
- macOS: `~/Library/Application Support/natuPresence`
- Linux: `~/.local/share/natuPresence` (`XDG_DATA_HOME` を設定している場合はその中)

## 保存期間と削除

制作履歴は、自分で削除するまで残ります。本ツールをプロジェクトから取り除いても残ります。

- プロジェクトごとに削除: 「プロジェクト」で選び、「履歴を削除」を押します。それ以前の自動バックアップには残ります。
- すべて削除: 「設定」の「すべての履歴」にある「削除」を押します。自動バックアップも削除します。
- 設定も含めて削除: Unity をすべて終了し、保存先のフォルダーを削除します。

書き出した JSON と CSV には、プロジェクトの名前と作業時間が含まれます。共有するときはご注意ください。

## 変更とお問い合わせ

扱う情報が変わるときは、この文書と変更履歴でお知らせし、必要な場合は改めて同意を求めます。

お問い合わせは [GitHub Issues](https://github.com/natuki53/natuPresence/issues) へお願いします。公開される場所のため、個人情報は書かないでください。

# natuPresence Privacy Policy

Last updated: December 20, 2026

## Summary

- Discord sharing, VRChat sharing and time tracking are off by default. Each starts only when you turn it on.
- Your work history is stored only on this computer. It is never sent to the developer or anyone else.
- There is no server run by the developer, no usage analytics and no advertising.
- natuPresence never asks for or stores your VRChat or Discord password, tokens or Client Secret.

## Information passed to Discord

When "Show in Discord" is on, natuPresence passes the following to the Discord app running on this computer.

- Type of work, build target, project display name (or folder name if unset) and elapsed time (on by default for new setups, each can be turned off)
- Avatar, world, scene and selected object names, Unity and VRChat SDK versions, your own text and link buttons (off by default, only the items you turn on)
- The shared natuPresence Application ID (or your custom Application ID if set) and the Unity process ID

Discord shows this on your profile and elsewhere, and other people can see it depending on your Discord settings. The [Discord Privacy Policy](https://discord.com/privacy) applies to information passed to Discord.

In detailed mode, natuPresence uses component types and shader names to choose labels such as “Setting up menus” or “Adjusting Poiyomi”. It does not send the shader names or lock identifiers used for detection.

When you stop sharing, natuPresence asks Discord to clear the status.

natuPresence keeps the connection open while Unity reloads scripts. It temporarily passes the connection handle, Application ID and last send time through Unity’s session state. This handoff contains no activity text or Discord responses.

## Information passed to VRChat

VRChat sharing is off by default. When enabled, natuPresence sends chatbox messages to VRChat on this computer at the times you choose. It uses OSC over UDP at `127.0.0.1:9000` with the address `/chatbox/input`. **Other people nearby can see these messages.**

Discord and VRChat share the language, display mode, activity, elapsed time and privacy settings on the Presence tab. Simple mode omits activity details and respects your setting for time since Unity started. In Custom mode, VRChat still uses the automatically detected activity.

VRChat messages exclude project, avatar, world, scene and object names, custom text, links, the build target and Unity and VRChat SDK versions.

On Windows, only the Unity editor eligible to send automatic messages checks the executable name of the foreground window locally. It checks whether Y, Enter or Esc is down only when VRChat is in the foreground. Y pauses automatic messages for up to 120 seconds while you type. Enter starts a 10-second wait before automatic messages resume. Esc cancels typing and resumes updates immediately. These checks are off while Unity is idle or you are away, in manual-only mode or when privacy is set to show nothing.

natuPresence never stores or sends the text you type in VRChat, keystroke history or the names of other apps. When Unity reloads scripts, this feature temporarily retains the pause state and its expiration time in the Unity session. It also retains the send time and activity category to prevent duplicate messages. This handoff excludes message text and names such as project and avatar names.

Turning off or pausing Discord sharing leaves VRChat sharing active. Turning off VRChat sharing stops new messages. The last one disappears according to the chatbox settings in VRChat.

## Information stored on this computer

Using any feature, including Discord or VRChat sharing alone, stores the following on this PC to apply project settings and recognize moved or copied projects.

- The project name, the display name you set, and the type of project
- The project location, identifier and registration time

Enabling time tracking also stores the following information.

- Working, away and processing time, type of work and build target
- Date, duration and result of builds and uploads

Whether or not tracking is on, natuPresence stores your settings and the information needed to coordinate several Unity editors (process IDs and times of running editors). It also stores a number that identifies the project in the project's `UserSettings` folder.

It does not store what you type, the contents of scenes or assets, images, VRChat account information or Blueprint IDs. Time tracking uses only the time of your last input to tell whether you are active.

The data is stored in:

- Windows: `%LOCALAPPDATA%\natuPresence`
- macOS: `~/Library/Application Support/natuPresence`
- Linux: `~/.local/share/natuPresence` (or inside `XDG_DATA_HOME` if it is set)

## Retention and deletion

Your history is kept until you delete it, even if you remove natuPresence from a project.

- One project: select it on the Projects page and delete its history. Automatic backups made earlier still contain it.
- Everything: delete all history on the Settings page. Automatic backups are deleted too.
- Including settings: quit every Unity editor and delete the data folder.

Exported JSON and CSV files contain project names and working time. Take care when sharing them.

## Changes and contact

If the information handled by natuPresence changes, this document and the changelog will say so, and you will be asked for consent again when needed.

Please use [GitHub Issues](https://github.com/natuki53/natuPresence/issues) for questions. Issues are public, so do not include personal information.
