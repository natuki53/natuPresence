<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/brand/natuPresence-logo-white.svg">
    <img src="docs/assets/brand/natuPresence-logo-black.svg" alt="natuPresence" width="460">
  </picture>
</h1>

<p align="center">
  アバター改変やワールド制作の状況を Discord や VRChat に表示し、Unity プロジェクトごとの作業時間を記録するツールです。<br>
  Share your progress on Discord or in the VRChat chatbox and track your time across Unity projects.
</p>

<p align="center">
  <a href="https://natuki53.github.io/natuPresence/">Website</a> ·
  <a href="https://natuki53.github.io/vpm/">Add to VCC / ALCOM</a> ·
  <a href="https://natuki53.github.io/natuPresence/guide/">Documentation / 使い方</a> ·
  <a href="PRIVACY.md">Privacy / プライバシー</a> ·
  <a href="https://github.com/natuki53/natuPresence/releases/latest">Download</a>
</p>

## できること

- **Discord** に「アバターを改変中」「ワールドを制作中」「マテリアルを調整中」「アップロード中」などの作業内容と経過時間を表示します。
- **[VRChat のチャットボックス](docs/guide/index.md#vrchat-のチャットボックスに表示する)** に OSC で作業状況を表示します。Modern（既定）など 6 種類のデザインを送信前にプレビューできます。
- **作業時間の記録** をオンにすると、複数のプロジェクトの作業時間、離席時間、ビルドとアップロードの回数を、この PC の中だけに記録します。
- **ダッシュボード** で、今日・今週・今月・累計の作業時間を、プロジェクト別、アバターとワールド別に確認できます。
- **Presence** タブの表示言語、表示方法、作業内容、経過時間、公開範囲は Discord と VRChat で共通です。プロジェクト名やアバター名、自由入力の文章、リンクは VRChat に送りません。

Discord への表示、VRChat への表示、作業時間の記録は、それぞれオン・オフできます。初期設定ではすべてオフです。

## インストールと初回設定

1. [配布ページ](https://natuki53.github.io/vpm/) でリポジトリを追加し、VCC / ALCOM のプロジェクト管理画面で **natuPresence** を追加します。[ZIP からの導入](docs/guide/index.md#zip-から導入する場合) もできます。
2. Unity で **Tools → natuPresence → ウィンドウを開く** を選びます。
3. 必要な機能にチェックを入れて **始める** を押します。デスクトップ版 Discord に自動接続できます。Application ID の入力や画像登録は不要です。

**Discord への表示を選ぶとプロジェクト名の表示が既定でオンになります。** 表示名が未設定の場合はフォルダー名を使います。非公開にしたい場合は「始める」を押す前にチェックを外してください。プロジェクト名と場所は、いずれかの機能を使うと識別用に PC 内にも保存されます。

**VRChat で使う場合** は、同じ PC の VRChat で OSC を有効にします。チャットボックスは周囲の人にも見えます。初回設定でオフのまま「始める」を押すと、送信前に「VRChat」タブでプレビューを確認し、デザインと送信間隔（既定は 5 秒ごと）を選べます。

Windows では VRChat が前面にあるとき、Y・Enter・Esc の押下状態からチャット入力を推定して自動送信を一時停止します。VR などで会話の上書きを避けたいときは [送信間隔を「手動のみ」に設定](docs/guide/index.md#チャットで会話するとき) してください。

[操作ガイド](docs/guide/index.md) は Unity 内の **情報 → 操作ガイド** でも読めます。[プライバシーポリシー](PRIVACY.md) で保存内容と削除方法を確認できます。

## 開発とサポート

[変更履歴](CHANGELOG.md) · [開発・テスト手順](CONTRIBUTING.md) · [不具合の報告](https://github.com/natuki53/natuPresence/issues)

ログやスクリーンショットから個人情報、未公開の作品名、認証情報を取り除いてください。履歴データやプロジェクト一式の添付は不要です。

## 動作環境

- Unity 2022.3 (VRChat が指定するバージョン)
- VRChat SDK - Avatars / Worlds は任意です。導入していないプロジェクトでも使えます。
- Windows と macOS（Apple Silicon）の Unity 2022.3.22f1 で動作を確認しています。Linux は実機未確認です。 OSC チャットボックス機能は Windows のデスクトップ版 VRChat で確認しています。macOS・Linux、VR 機器での OSC 動作、他の参加者から見た表示は未確認です。会話中の自動更新を避けるには「手動のみ」を選んでください。

## ライセンス

[MIT License](LICENSE.md)

natuPresence は個人が開発した非公式のツールです。Discord Inc.、Unity Technologies、VRChat Inc. が提供・承認・後援するものではなく、各社との提携関係もありません。[サードパーティーライセンス](THIRD_PARTY_NOTICES.md) もご覧ください。
