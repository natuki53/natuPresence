# natuPresence プライバシーポリシー

最終更新日: 2026 年 12 月 18 日

natuPresence (以下「本ツール」) が扱う情報と、その使い方を説明します。An English version follows the Japanese text.

## 要点

- 最初の画面で機能を選ぶまで、Discord への送信も作業時間の記録も行いません。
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

## この PC に保存する情報

どちらかの機能を使うと、プロジェクトごとの設定を適用し、移動や複製を見分けるために、次の情報をこの PC に保存します。Discord への表示だけを使う場合も同じです。

- プロジェクトの名前、自分で付けた表示名、種類 (アバター・ワールドなど)
- プロジェクトの場所、識別番号、登録日時

「作業時間を記録する」をオンにすると、さらに次の情報を保存します。

- 作業・離席・処理待ちの時間、作業の種類、ビルドターゲット
- ビルドとアップロードの日時、所要時間、成否

記録のオン・オフにかかわらず、設定の内容と、複数の Unity を調整するための情報 (起動中の Unity のプロセス番号と時刻) を保存します。また、プロジェクトの `UserSettings` フォルダーに、プロジェクトを見分けるための番号を保存します。

キーボードで入力した内容、シーンやアセットの内容、画像、VRChat のアカウント情報、Blueprint ID は保存しません。操作の有無を調べるときも、操作した時刻だけを使います。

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

Last updated: December 18, 2026

## Summary

- Nothing is sent to Discord and no time is recorded until you choose the features on the first screen.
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

## Information stored on this computer

Using either feature, including Discord sharing alone, stores the following on this PC to apply project settings and recognize moved or copied projects.

- The project name, the display name you set, and the type of project
- The project location, identifier and registration time

Enabling time tracking also stores the following information.

- Working, away and processing time, type of work and build target
- Date, duration and result of builds and uploads

Whether or not tracking is on, natuPresence stores your settings and the information needed to coordinate several Unity editors (process IDs and times of running editors). It also stores a number that identifies the project in the project's `UserSettings` folder.

It does not store what you type, the contents of scenes or assets, images, VRChat account information or Blueprint IDs. Activity is detected only from the time of your last input.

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
