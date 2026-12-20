# 開発とコントリビューション

不具合の報告、ドキュメントの改善、コードの変更を歓迎します。[使い方](docs/guide/index.md) と [変更履歴](CHANGELOG.md) もご覧ください。

## 不具合を報告する

GitHub Issues で同じ症状の報告があるか確認してください。新しい報告には、OS、Unity、VRChat SDK、natuPresence のバージョンと、再現手順、期待した結果、実際の結果を記載します。

画像やログを共有するときは、アカウント情報、ローカルパス、未公開の作品名を取り除いてください。制作履歴のファイルは添付しないでください。

## 開発環境を用意する

このリポジトリは Unity のローカルパッケージです。動作確認用の Unity プロジェクトは別に用意します。

1. このリポジトリを Unity プロジェクトの外にクローンします。
2. **Window > Package Manager > + > Add package from disk…** でリポジトリ直下の `package.json` を選びます。
3. `Editor/` を編集して Unity に戻り、Console と **Tools > natuPresence** を確認します。

動作確認用プロジェクトの `Packages/manifest.json` に、`Packages/` からの相対パスで指定することもできます。`testables` はテストの実行に使います。

```json
{
  "dependencies": {
    "com.natuki.natupresence": "file:../../natuPresence"
  },
  "testables": [
    "com.natuki.natupresence"
  ]
}
```

動作確認で自分の制作履歴や設定を変えないように、環境変数 `NATUPRESENCE_DATA_DIR` に別のフォルダーの絶対パスを指定して Unity を起動してください。

```powershell
$env:NATUPRESENCE_DATA_DIR = "$env:TEMP\natuPresence-dev"; & "C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe" -projectPath "C:\path\to\project"
```

## 構成

| フォルダー | 内容 |
| --- | --- |
| `Editor/Core` | 起動と終了、各機能の組み立て、時計やログなどの共通処理 |
| `Editor/Detection` | 操作、編集、処理中の状態の検知と、表示する作業内容の決定 |
| `Editor/Integrations` | VRChat SDK と外部ツールとの連携。SDK の型を使うものは別のアセンブリに置く |
| `Editor/Privacy` | 公開してよい情報の選別と、送信する文字列の検査 |
| `Editor/Discord` | 表示内容の作成と、Discord アプリとの通信 |
| `Editor/Chatbox` | VRChat のチャットボックス用の文章の組み立てと OSC 送信 |
| `Editor/Tracking` | 作業・離席・処理待ちの時間の計測 |
| `Editor/Storage` | 制作履歴の保存、集計、書き出しと読み込み |
| `Editor/Coordination` | 複数の Unity の間で、表示と計測を行う 1 つを決める処理 |
| `Editor/Projects` | プロジェクトの識別 |
| `Editor/Settings`、`Editor/Localization`、`Editor/UI` | 設定、文言、画面 |

守っていること:

- 同意の前に、検知・記録・通信を始めない。
- Discord に送る文字列は、必ず `PublicContext` と `TextGuard` を通す。
- VRChat に送る文章には、作業の種類、詳細、経過時間のうち公開できる項目だけを使う。Discord の公開設定で許可された名前や自由入力の文章も含めない。
- 公開した版のデータベースの構造は書き換えず、`HistoryDatabase` の移行を末尾に追加する。
- VRChat SDK や外部ツールを必須にしない。非公開の API を使わない。
- 画面の文言は `ja.json` と `en.json` の両方に追加する。
- 画面の色は Unity の変数を使い、入力欄は共通の行 (`np-field`) で作る。
- 毎フレームの処理を増やさない。時間のかかる処理は別のスレッドで行う。

## 変更を検証する

**Window > General > Test Runner > EditMode** から `natuPresence.Editor.Tests` を実行します。テストは一時フォルダーを使い、制作履歴や設定を変更しません。Discord との通信には代わりのサーバーを使います。OSC 送信のテストは同じ PC の一時ポートで受信し、VRChat には送りません。

VRChat SDK との連携のテスト `natuPresence.Editor.VRChat.Tests` は、SDK を導入したプロジェクトで、**Project Settings > Player > Scripting Define Symbols** に `NATUPRESENCE_SDK_TESTS` を追加すると表示されます。

| 変更箇所 | 確認内容 |
| --- | --- |
| 検知、SDK 連携 | SDK なし、Avatars、Worlds の各プロジェクトでのテスト。失敗やキャンセルの後に状態が残らないこと。 |
| 送信内容 | 非公開の情報が、カスタムの文章やリンクを通しても送信されないこと。 |
| VRChat のチャットボックス | 6 種類のプレビューと送信内容の一致、送信のタイミング、公開範囲と待機・離席時の停止。 |
| 記録、複数の Unity | 2 つの Unity を開いた状態での切り替え、強制終了後の復旧。 |
| UI | 日本語と英語、ダークとライト、幅の狭いウィンドウでの表示と操作。 |

Unity のテストは GitHub Actions では実行しません。実行した環境と結果をプルリクエストに記載してください。

## プルリクエストを作成する

- 変更の目的に合わせて `fix/`、`feat/`、`docs/` などで始まるブランチを使います。
- Unity のアセットは対応する `.meta` と一緒に管理します。ファイルを移動するときは GUID を維持してください。
- 利用者に影響する変更は `CHANGELOG.md` にまとめます。扱う情報が変わるときは `PRIVACY.md` も更新します。
- 外部のコードや素材を追加するときは、出典とライセンスを `THIRD_PARTY_NOTICES.md` に記載してください。
- 個人の設定、制作履歴、個人用の Application ID、認証情報、再配布できない素材は含めないでください。配布用の公開 ID は `Product.DiscordApplicationId` で管理します。

## Web ページと操作ガイド

GitHub Pages は `main` の `/docs` から公開します。トップは `docs/index.html`、操作ガイドは `docs/guide/index.md`、共通レイアウトは `docs/_layouts/default.html` です。スタイル、スクリプト、画像は `docs/assets/` に置きます。

ガイドの Markdown は Unity のオフライン表示にも使います。画像がなくても手順が分かるように書き、スクリーンショットには架空のプロジェクトとサンプルデータを使います。Unity で使う絵柄 18 枚は `docs/discord-assets~/` に置きます。

`github-pages` gem が入った環境では、リポジトリ直下から次のコマンドでローカル表示を確認できます。

```sh
jekyll serve --source docs --destination docs/_site --baseurl /natuPresence
```

[トップ](http://127.0.0.1:4000/natuPresence/) と [操作ガイド](http://127.0.0.1:4000/natuPresence/guide/) を開き、スマートフォンの幅で目次検索と画像拡大も確認します。

## 配布用 ZIP を確認する

リポジトリ直下で PowerShell 7 を使って実行します。

```powershell
pwsh -NoProfile -File .github/package.ps1
```

スクリプトは **現在のコミット (HEAD)** のパッケージ情報、Unity のメタデータ、GUID、アセンブリ定義、文言の過不足を確認し、`com.natuki.natupresence-<version>.zip` を生成して SHA-256 を表示します。未コミットの変更は含まれません。GitHub Actions でも同じ確認を行います。

### メンテナー向けのリリース手順

1. `package.json` と `Editor/Core/Product.cs` のバージョン、`CHANGELOG.md` の見出しをそろえます。
2. 配布予定のコミットから ZIP を生成し、動作確認用のプロジェクトで導入とテストを行います。
3. 公開リポジトリ `natuki53/natuPresence` の Actions 変数 `VPM_RELEASE_ENABLED` を `true` に設定し、検証したコミットに正式版のタグ (例 `v0.1.0`) をプッシュします。
4. GitHub Releases の ZIP と Pages の操作ガイドを確認します。初回は [配布一覧の管理手順](https://github.com/natuki53/vpm/blob/main/CONTRIBUTING.md) に従い、公開後に `packages.json` と一覧の README を更新します。登録後の正式版は一覧の更新時に取り込まれます。
