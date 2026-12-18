<div id="top"></div>

<h1>
  <img src="Assets/StoreLogo.png" alt="LocalCompanion" width="40" height="40" style="vertical-align: middle; margin-right: 10px;">
  LocalCompanion
</h1>

<p align="center"><strong>Windows 向けのローカル LLM チャットアプリケーションです。RAG、キャラクター設定、VOICEVOX に対応します。クラウド API キーは不要です。</strong></p>

<p align="center">
  <a href="https://github.com/sin99999/LocalCompanion/actions/workflows/ci.yml"><img src="https://github.com/sin99999/LocalCompanion/actions/workflows/ci.yml/badge.svg" alt="Build and test"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License"></a>
  <a href="https://github.com/sin99999/LocalCompanion/releases"><img src="https://img.shields.io/github/v/release/sin99999/LocalCompanion?label=release" alt="Release"></a>
</p>

<p align="center">
  <a href="https://github.com/sin99999/LocalCompanion/releases">ダウンロード（Releases）</a> ·
  <a href="docs/Troubleshooting.md">トラブルシューティング</a> ·
  <a href="CONTRIBUTING.md">開発への参加</a>
</p>

## 使用技術一覧

<p style="display: inline">
  <img src="https://img.shields.io/badge/-C%23-239120.svg?logo=csharp&style=for-the-badge&logoColor=white" alt="C#">
  <img src="https://img.shields.io/badge/-.NET_10-512BD4.svg?logo=dotnet&style=for-the-badge" alt=".NET 10">
  <img src="https://img.shields.io/badge/-WinUI_3-0078D4.svg?logo=windows&style=for-the-badge" alt="WinUI 3">
  <img src="https://img.shields.io/badge/-SQLite-003B57.svg?logo=sqlite&style=for-the-badge&logoColor=white" alt="SQLite">
  <img src="https://img.shields.io/badge/-llama.cpp-000000.svg?style=for-the-badge" alt="llama.cpp">
  <img src="https://img.shields.io/badge/-Julia--1-9558B2.svg?style=for-the-badge" alt="Julia-1">
</p>

## 目次

1. [LocalCompanion とは](#localcompanion-とは)
2. [動作条件](#動作条件)
3. [フォルダ構成（配布 ZIP）](#フォルダ構成配布-zip)
4. [起動と終了](#起動と終了)
5. [初回起動について](#初回起動について)
6. [主な機能](#主な機能)
7. [データの保存場所](#データの保存場所)
8. [読み上げ（VOICEVOX）](#読み上げvoicevox)
9. [スマートフォンから接続する](#スマートフォンから接続する)
10. [よくある質問](#よくある質問)
11. [困ったとき](#困ったとき)
12. [ライセンス・変更履歴](#ライセンス変更履歴)

## LocalCompanion とは

Windows 向けのローカル AI チャットアプリケーションです。会話・資料検索（RAG）・音声読み上げを、原則として **お使いの PC 内だけ** で処理します。クラウド API キーは不要です。

ソースコードの改変およびフォークは、[LICENSE](LICENSE)（MIT License）の範囲で自由に行えます。著作権は LocalCompanion Project に帰属します。

<p align="right">(<a href="#top">トップへ</a>)</p>

## 動作条件

| 項目 | 要件 |
|------|------|
| オペレーティングシステム | Windows 10 ビルド 17763 以降 |
| ランタイム | [.NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0)（未導入の場合は、初回のみインストールが必要です） |
| WebView2 | [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)（**必須**。会話画面の表示に使用。Windows 11 では通常 OS に含まれます。Windows 10 でも多くの環境で導入済みですが、無い場合は Evergreen ランタイムをインストールしてください。ZIP には同梱しません） |
| ネットワーク | 初回起動時に、会話用の AI エンジンと既定のチャットモデルをダウンロードします（お手持ちの GGUF を指定したときは、そのチャットモデルの取得をスキップします）。会話用のエンジンが起動できたあと、既定では判断用モデル Julia-1 のファイルも取得します。この取得は、お手持ちの GGUF を選んでもスキップしません。任意の更新確認で GitHub にアクセスすることがあります |
| 読み上げ | 任意です。[VOICEVOX](https://voicevox.hiroshiba.jp/) を別途インストールしてください |

WinUI の実行に必要なファイルはアプリに同梱されています。別途「開発者モード」をオンにする必要はありません。**WebView2 Runtime は同梱されない**ため、上記のとおり別途必要です（Edge 本体とは別コンポーネントです）。GitHub Actions のバッジはビルドとテストの結果です。配布 ZIP は [Releases](https://github.com/sin99999/LocalCompanion/releases) にあります。

<p align="right">(<a href="#top">トップへ</a>)</p>

## フォルダ構成（配布 ZIP）

GitHub Releases の Assets から **`LocalCompanion-{バージョン}.zip`**（例: `LocalCompanion-1.3.5.zip`）をダウンロードし、展開してください。

ZIP を展開すると、おおむね次の構成になります（`data\` と `tools\` は初回起動後に作成されます）。

| パス | 内容 |
|------|------|
| `LocalCompanion.exe` | アプリケーション本体です |
| `appsettings.json` | 既定の接続先・RAG 設定などです |
| `Assets\` | アイコンなどです |
| `scripts\` | llama-server 補助スクリプトです |
| `models\` | GGUF モデルの保存フォルダです（初回ダウンロード先・mmproj の取得先） |
| `characters\` | キャラクター JSON です |
| `docs\` | トラブルシューティング・ヘルプ HTML です |
| `data\` | 会話・RAG・各種設定です（実行時に自動作成されます） |
| `tools\llama-cpp\` | 会話用の llama-server です（初回起動時に自動取得します） |
| `tools\Julia\` | 判断用の Julia-1（`Julia-1-Q8_0.gguf`）です。会話用のエンジンが起動できたあと、既定で作成します。CPU で動かすときは、別の llama-server もここへ取得します |

詳しいモデル配置は [models/README.md](models/README.md)、キャラクター設定は [characters/README.md](characters/README.md) をご覧ください。

<p align="right">(<a href="#top">トップへ</a>)</p>

## 起動と終了

### 起動

1. 配布フォルダ内の **`LocalCompanion.exe`** をダブルクリックします。
2. 初回は言語選択・セットアップ表示のあと、チャット画面が開きます（数分かかることがあります）。
3. すでに起動しているときに exe を再度開くと案内が表示され、2 つ目のウィンドウは開きません。

### 終了

ウィンドウ右上の **×** をクリックして終了します。

<p align="right">(<a href="#top">トップへ</a>)</p>

## 初回起動について

初回起動時の流れは次のとおりです。

1. **言語選択**（日本語 / English / Español / Português / Deutsch / Français / Русский / 简体中文 / 繁體中文 / 한국어）
2. **初回セットアップ**。先に、GGUF のフォルダがあるかを聞きます。無いときだけ、既定のチャットモデルを取得します
3. **自動準備**。準備の進み具合を表示します

### お手持ちの GGUF がある場合（推奨・先に聞きます）

初回セットアップ画面で **GGUF フォルダを選ぶ** と、指定フォルダ内の GGUF を読み取り専用で利用できます（フォルダ内のファイルは変更しません）。複数ある場合は **ファイルサイズが最小のチャット用 GGUF** を自動選択します。既定のチャットモデルのダウンロードは行いません。判断用の Julia-1 の取得は、この選択ではスキップしません。

vision 用の mmproj が必要な場合は、**アプリ側の `models\` フォルダ** に取得します（ユーザーの GGUF フォルダには書き込みません）。

### 持っていない場合（自動で取得）

| 内容 | 説明 |
|------|------|
| llama-server | この PC で AI を動かすエンジンです（llama.cpp） |
| 既定のチャットモデル | Google **Gemma 4 E2B（QAT）** `gemma-4-E2B_q4_0-it.gguf`（`models\` が空の場合） |
| vision 用ファイル（mmproj） | 画像を読むときに必要です。アプリは、自分の `models\` フォルダに取得します |
| Julia-1 | 判断用モデルのファイルです。既定ではオンです。`tools\Julia\Julia-1-Q8_0.gguf` を取得します。お手持ちのチャット用 GGUF を選んでも、この取得はスキップしません。**設定 → 基本設定** で止められます |

アプリは、お使いの GPU を確認し、適した設定で llama-server を起動します。持っていない場合の初回は、**インターネット接続** が必要です。会話用の llama-server が起動できたあと、Julia-1 の取得を別途始めます。CPU で動かすときは、別の llama-server も `tools\Julia` に取得します。GPU で動かすときは、会話用に取得した llama-server を使います。

2 回目以降は、準備が済んでいれば、すぐ使い始められます。

<p align="right">(<a href="#top">トップへ</a>)</p>

## 主な機能

| 機能 | 説明 |
|------|------|
| チャット | この PC の AI と会話します。キャラクター設定と会話履歴を使えます。**デフォルト AI** の会話は、左の履歴一覧に表示されません |
| 画像の生成プロンプト | 画像ファイルを添付すると、PNG に保存されている生成時のプロンプトを読み、Stable Diffusion 用のプロンプトを作り直す手がかりにします。JPEG に同じ文章が文字として残っている場合も読みます。クリップボードから貼った画像や、画素の中だけに隠した情報は読めません |
| 資料検索（RAG） | 登録したテキスト資料を検索して、回答に反映します。アプリは、語どうしの関係を概念グラフとして索引します。全体を見渡す質問では、まとまりごとに探します。設定の RAG から、索引を作り直せます。文字の無いスキャン画像だけの PDF は、文字認識に対応していません。取り込みのあと、既定では、ローカル AI が本文の主張を別のノートに残します。元の資料は残したままです。見渡す質問ではそのノートも参照し、食い違う主張は決めずに並べます。法令の条文を聞く質問では、ノートではなく検索した原文を使います |
| 会話の要約 | 名前付きキャラクターとの会話で、入りきらない古い発言を短い要約として残します（**設定 → 基本設定** の「会話が長いとき要約を残す」。既定ではオンです。デフォルト AI では使いません） |
| Web 参照 | メッセージに書いた URL を、アプリが自動で取得します。「調べて」「ネットから探して」と頼むと、Web 検索もします。API キーは不要です。画面の設定には、これをオフにする項目がありません。`appsettings.json` の `WebSearchEnabled` を false にするとオフになります |
| Julia-1 | 返事を書くモデルとは別に動きます。送られた文章を読みますが、返事の文章は書きません。「ウェブで」と書いたとき、法令の名前を書いたとき、登録した資料の名前を書いたときは、アプリがその書き方のまま調べます。どの情報を使うか文章から判断できないときだけ、Julia-1 が登録した資料を見るか、外のウェブを見るか、会話のままにするかを選びます。**設定 → 基本設定** で、使うか止めるか、動かす場所（自動、GPU、CPU）、起動のたびに取り直すかを選べます。自動では、モデルファイルがグラフィックカードの空きメモリに全部入るときだけ GPU を使います。ライセンスは Apache License 2.0 です |
| チャット書き出し | 「デスクトップに保存して」などと頼むと、回答をテキストファイルとして保存します。保存の依頼を受け取ると実行します。同じ名前のファイルがあるときは、チャットで上書きするか別名にするかを確認します。キャラクター設定の提案とは別で、設定ファイルを書き換える確認は出ません |
| 会話からキャラクターを育てる | **設定 → キャラクター設定** で有効にできます（既定ではオフです）。スマートフォンの設定からも、同じ切り替えができます。スマートフォンでの会話の提案は、スマートフォンの確認で承認したときだけ保存されます。パソコン画面での会話の提案は、このパソコンの確認ダイアログで承認したときだけ保存されます |
| 長期記憶 | 名前付きキャラクターごとに、短い事実を PC 内に保存します。**今の話題と関係があるときだけ**、自然に触れることがあります。あいさつなど、関係の無い短い文では差し込みません。一覧の表示も、手での追加もありません（**設定 → 基本設定**）。デフォルト AI には長期記憶はありません |
| 音声入力 | Windows の音声認識で入力します（**設定 → 基本設定** で有効にします） |
| MCP | **設定 → 基本設定** で「MCP を使う」をオンにすると、同じパソコンで今サインインしている Windows の利用者から、開いている LocalCompanion へ 1 件の会話を送れます。Cursor で動くことは確認しました。Claude Code、Codex、Antigravity、VS Code でも、同じ実行ファイルと引数を使います。どのファイルに書くかはアプリごとに違い、その画面はここでは開いて確かめていません。ほかのパソコンや別の Windows ユーザーからは利用できません。また、Web ページの取得・ファイルの書き込み・キャラクター設定の変更・長期記憶の保存は行いません。設定方法はアプリの設定画面で確認できます。Cursor などから AI どうしで話す必要がなければ、オフのままで構いません。はじめはオフです |
| モデル管理 | 付属の `models\` と、指定した **追加モデルフォルダ** を一覧に出します。適用すると、llama-server を再起動します |
| 読み上げ | VOICEVOX で、返答を音声で再生します（入れるかどうかは任意です） |
| スマートフォン連携 | はじめはオフです。家の中の同じネットワーク、または家の外では Tailscale 経由で、Android アプリから会話と読み上げを使えます。手順は [スマートフォンから接続する](#スマートフォンから接続する) にあります |
| 画面言語 | 日本語 / English / Español / Português / Deutsch / Français / Русский / 简体中文 / 繁體中文 / 한국어（足りない文言は日本語。アプリ内ヘルプ HTML は日本語と英語） |

### チャットのオプション（＋メニュー）

| 項目 | 説明 |
|------|------|
| **資料検索** | 登録した資料を、回答に反映します |
| **推論** | 最初はオフです。起動したあとのやり取りを軽くするためです。モデルに考えさせてから答えさせたいときは、オンにしてください。オンにすると、考える過程を会話に出します |
| **履歴** | 同じスレッドの過去のやり取りを、モデルに渡します（オフにすると、毎回その質問だけになります） |

URL 添付・メッセージ内 URL の取得上限は **2 MB** です。Web 検索で開く各ページは最大約 **512 KB** です（いずれも RAG 取込とは別の上限です）。メッセージに `https://...` と書くと、アプリがその内容を取り込みます。「調べて」「ネットから探して」と頼むと、Web 検索も行います。既定は DuckDuckGo の HTML で、API キーは不要です。`appsettings.json` の `WebSearchEnabled` でオフにできます。ただし、刑法・労基法などの法令条文と、「資料から検索」の質問では、Web 検索ではなく、登録資料（RAG）を優先します。

<p align="right">(<a href="#top">トップへ</a>)</p>

## データの保存場所

会話履歴・RAG 資料・各種設定は、通常 **exe と同じフォルダ内の `data\`** に保存されます。  
`data\` に書き込めない場合（例: Program Files 配下）は、`%LocalAppData%\LocalCompanionLlama\` に保存されます。  
Visual Studio や `dotnet build` からの起動（`bin\Debug` など）も、配布 ZIP とは異なり `%LocalAppData%\LocalCompanionLlama\` を使います。

| ファイル（例） | 内容 |
|----------------|------|
| `rag.db` | 会話履歴・RAG インデックス |
| `language-settings.json` | 画面の言語 |
| `character-settings.json` | 応答の調整設定 |
| `model-library.json` | 追加モデルフォルダなどのライブラリ設定 |

アプリ内 **設定 → このアプリについて** から、データのバックアップ（ZIP 書き出し）ができます。

チャット書き出しの保存先は、依頼に応じて Desktop / Documents / Downloads / USB / 指定フォルダなどです。「アプリのフォルダに」など exe 横を指定した場合は、`data\exports\`（または LocalAppData 側の `exports\`）へ保存します。Windows や Program Files 配下などへの書き込みは拒否します。

**注意:** `LocalCompanion.exe` ごとフォルダを移動・コピーする場合は、`data\` フォルダも一緒に移してください（LocalAppData 側を使っている場合は、そちらのフォルダを確認してください）。

<p align="right">(<a href="#top">トップへ</a>)</p>

## 読み上げ（VOICEVOX）

読み上げ機能は **VOICEVOX**（無料の日本語音声合成ソフト）を別途インストールすると使えます。

1. [VOICEVOX 公式サイト](https://voicevox.hiroshiba.jp/) からインストールします
2. LocalCompanion を **再起動**します（または設定画面を開き直します）。インストールを検出すると **VOICEVOX** タブが表示されます
3. エンジンに初めて繋がったとき、設定ファイルがまだ無ければ「**読み上げを有効**」と「**返答を自動読み上げ**」をオンにして保存します。話者の変更や、オフへの切り替えは **設定 → VOICEVOX** で行います（変更は自動保存されます）

VOICEVOX **未インストール時は VOICEVOX タブは表示されません**。チャット・資料検索など **他の機能は通常どおり** 使えます。

### Installing VOICEVOX (for English-speaking users)

The official VOICEVOX installer is **Japanese only**. If you cannot read the screens:

1. Use a translation tool (for example Google Lens) on the installer text.
2. You can usually proceed by **clearing every checkbox** on each screen and clicking **Next** until installation finishes.

Then **restart LocalCompanion** (or reopen Settings) so the **VOICEVOX** tab appears. The first time the engine is reached, if a settings file does not exist yet, LocalCompanion turns on **Enable speech** and **Auto-read replies** and saves that choice. Open **Settings** → **VOICEVOX** to choose a speaker or turn speech off. Changes are saved automatically.

<p align="right">(<a href="#top">トップへ</a>)</p>

## スマートフォンから接続する

Android 向けの [LocalCompanionMini](https://github.com/sin99999/LocalCompanionMini) から、このパソコンの会話と読み上げを使えます。はじめはオフです。接続先のアドレスとペアリング鍵は、配布 ZIP にもソースにも入っていません。お使いのパソコン側で生成します。

1. **設定 → 基本設定** で「スマートフォン連携（遠隔接続）を使う」をオンにします。
2. 「接続先とペアリング鍵の設定」を開きます。
3. 待ち受けアドレスを選びます。`127.0.0.1` は、このパソコン自身です。スマートフォンからは届きません。Tailscale を入れたあとで一覧に出ないときは、「一覧を更新」を押してください。
4. 「表示」を押してから、QR を読み取るか、接続情報をスマートフォンのアプリへ渡します。表示していないあいだは、接続情報をコピーできません。
5. 使わないときは、オフのままにしてください。

家の中の同じネットワークだけで使うときは、一覧の自宅ネットワークのアドレスを選びます。この場合、Tailscale は不要です。スマートフォンも、その同じネットワークへ接続してください。

家の外からつなぐときは、パソコンとスマートフォンの両方に [Tailscale](https://tailscale.com/) をインストールし、同じアカウントでログインしてください。待ち受けアドレスは、`100.64` から始まるアドレス（一覧では VPN / Tailscale）を選びます。スマートフォン側でも Tailscale を接続したままにしてください。Tailscale のホスト名ではなく、一覧に出た数字のアドレスを使います。家の中でも、待ち受けをこのアドレスにしたときは、スマートフォンの Tailscale を接続したまま使います。

インターネット上の公開アドレスでは待ち受けません。`0.0.0.0` も選べません。ルーターでポートを開く必要はありません。開かないでください。

会話用のエンジンと VOICEVOX は、このパソコンの中（`127.0.0.1`）のままです。スマートフォンから届くのは、上で選んだ待ち受けだけです。スマートフォンで読み上げの話者を選ぶと、このパソコンの VOICEVOX の話者も同じものに替わります。話者以外の設定は変わりません。この選択は、LocalCompanionMini 0.3.8 以降の設定から行えます。スマートフォンの設定から、「会話からキャラクターを育てる」も切り替えられます。スマートフォンでの会話の案は、スマートフォンの確認で承認したときだけ保存されます。スマートフォンの写真は、このパソコンへ送ってから、このパソコンのモデルが読みます。画像を読むには、このパソコンで画像入力に対応したモデルと、合う mmproj が必要です。

Windows が受信を止めていると、スマートフォンから届きません。待ち受けをオンにして、スマートフォンから届くアドレスを選ぶと、このアプリは Windows に受信の許可を求めます。許可されるのは、このアプリの TCP ポートだけで、送信元は自宅のネットワークと Tailscale の範囲に限られます。ファイアウォール自体は切りません。インターネット全体には開けません。許可の画面で「いいえ」を選んだ場合も、設定画面のボタンからもう一度許可を求められます。

ペアリング鍵は、その Windows の利用者だけが読める形で保存します。アプリのバックアップには含めません。公開の issue やチャットへ貼らないでください。

<p align="right">(<a href="#top">トップへ</a>)</p>

## よくある質問

**Q. 会話や資料はインターネットに送信されますか。**  
A. 会話・RAG・添付の本文処理は PC 内で完結します。任意の更新確認で GitHub にアクセスすることがあり、VOICEVOX 利用時は VOICEVOX の更新確認でも GitHub にアクセスすることがあります。初回セットアップ、画像用ファイル（mmproj）の取得、Julia-1 の取得では Hugging Face 等へアクセスすることがあります。URL を読み込むときや、メッセージの URL を取るとき、「調べて」「ネットから探して」と頼んで Web を検索するときは、その先のサイトへアクセスします。既定の Web 検索は DuckDuckGo（HTML）で、検索語がそのサービスへ送られます（`appsettings.json` の `WebSearchEnabled` でオフにできます）。音声入力は Windows の音声認識を使うため、環境によってはオンライン認識になることがあります。

**Q. 起動時に「Windows によって PC が保護されました」と出ます。**  
A. コード署名を行っていないため、初回に表示されることがあります。「詳細情報」→「実行」で起動できます。

**Q. exe をダブルクリックしても起動しません。**  
A. [.NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0) のインストールが必要な場合があります。すでに起動しているときに exe を再度開くと、案内が出て、2 つ目の起動は終了します。先に開いているウィンドウをご確認ください。

**Q. 「すでに起動しています」と出ます。**  
A. LocalCompanion は同時に 1 つだけ起動できます。先に開いているウィンドウをご利用ください。何も見えない場合は、タスクバー・別のデスクトップ・最小化をご確認ください。見つからない場合は、タスクマネージャーで LocalCompanion を終了してから再起動してください。

**Q. チャット画面が真っ白／会話が表示されません。**  
A. [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) が未導入の可能性があります（必須コンポーネントです。Edge ブラウザ本体とは別です）。Windows 11 では通常入っています。無い場合は上記公式ページから Evergreen ランタイムをインストールしてください。

**Q. 初回のダウンロードが失敗します。**  
A. ネットワーク環境や、短時間に何度も起動し直したことによる制限が考えられます。しばらく待ってから再試行してください。お手持ちの GGUF がある場合は、初回セットアップでフォルダを指定すると既定モデルのダウンロードを省略できます。

**Q. 別の場所にある GGUF を使えますか。**  
A. 初回セットアップ、または **設定 → モデル選択** の「追加モデルフォルダ」で指定できます。指定フォルダは読み取り専用で、mmproj はアプリ側の `models\` に取得します。

**Q. 読み上げが動きません。**  
A. VOICEVOX のインストールと、設定画面での有効化が必要です。タブが無い場合は VOICEVOX を入れたあとアプリを再起動してください。設定の変更は自動で保存されます。読み上げが不要なら、インストールしなくても問題ありません。

**Q. スマートフォンから接続できますか。**  
A. できます。はじめはオフです。家の中の同じネットワークなら、そのアドレスを選びます。家の外からつなぐときは、パソコンとスマートフォンの両方に Tailscale を入れて、同じアカウントでログインし、`100.64` から始まるアドレスを選びます。手順は [スマートフォンから接続する](#スマートフォンから接続する) に書いてあります。公開のインターネットアドレスでは待ち受けません。

<p align="right">(<a href="#top">トップへ</a>)</p>

## 困ったとき

詳しい手順は [docs/Troubleshooting.md](docs/Troubleshooting.md) をご覧ください。

| 症状 | まず確認すること |
|------|------------------|
| 起動しない | [.NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0) をインストールします。「すでに起動しています」と出る場合は、タスクバー・別のデスクトップ・最小化を確認してください。見つからない場合はタスクマネージャーで LocalCompanion を終了してから再起動してください |
| チャット画面が空／真っ白 | [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) が入っているか（必須） |
| チャットが使えない | **設定 → モデル選択** の状態が「OK」になるまで数分待つ。ポート 8080 が他アプリや残った llama-server に使われていないか |
| 初回ダウンロード失敗 | インターネット接続。しばらく時間をおいて再試行。自前 GGUF があればフォルダ指定でスキップできます |
| スマートフォンから届かない | **設定 → 基本設定** で連携がオンか、待ち受けが `127.0.0.1` 以外か、スマートフォンが同じネットワークか Tailscale に入っているかを確認します。詳しくは [スマートフォンから接続する](#スマートフォンから接続する) です |
| DLL エラー | [Visual C++ 再頒布可能パッケージ（x64）](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) のインストール |

設定画面の **このアプリについて → ログフォルダーを開く** から、問題報告用のログを確認できます。

<p align="right">(<a href="#top">トップへ</a>)</p>

## ライセンス・変更履歴

| ドキュメント | 内容 |
|--------------|------|
| [LICENSE](LICENSE) | 本リポジトリのライセンス（MIT・著作権は LocalCompanion Project） |
| [SECURITY.md](SECURITY.md) | セキュリティ上の連絡 |
| [CHANGELOG.md](CHANGELOG.md) | 変更履歴 |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 報告・開発のしかた |
| [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) | サードパーティライセンス |
| [docs/Troubleshooting.md](docs/Troubleshooting.md) | トラブルシューティング（全文） |
| [docs/help/](docs/help/) | アプリ内ヘルプ用 HTML |

<p align="right">(<a href="#top">トップへ</a>)</p>
