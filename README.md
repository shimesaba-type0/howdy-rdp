# howdy-rdp

RDP のパスワードを Windows Hello で守って保存し、接続するときも Windows Hello で取り出す。そこだけちょっと新しい、Windows 11 向けの RDP クライアントです。

> パスワードを安全に保存して、安全に取り出して RDP するだけ。

はじめての方は、画面の絵で紹介する **[できること](docs/features.md)** と、順番に進める **[絵で見る使い方](docs/getting-started.md)** をどうぞ (English: [Features](docs/features.en.md) ・ [Picture guide](docs/getting-started.en.md))。

## 動画で見る

https://github.com/user-attachments/assets/897c1cac-258f-495a-bada-3e586ecd313e

紹介動画 (約 1 分 10 秒) です。音は消した状態で始まることがあります。そのときは、動画のスピーカーのマークを押すと音が出ます。

## 画面

![ホスト一覧の画面。左にグループごとのホストの一覧、右に選んだホストの詳細と接続ボタン](docs/images/main.svg)

ホスト一覧です。左にグループごとのホスト、右に選んだホストの詳細と「接続」ボタンが出ます。グループの色が帯に、本番・開発などのホストの色が左の線に付きます。

![接続中のウィンドウ。左に接続先のツリー、タイトル バーはグループの色、その下にホストの色の線と、タブのバー](docs/images/session.svg)

接続するとこのウィンドウにタブで開きます。タイトル バーはグループの色、すぐ下の線はホストの色です。上の小さな「つまみ」から、タブの切り替えやキーの送信ができます。左の接続先のツリーからも、ダブルクリックで接続できます。

<details>
<summary>ほかの画面</summary>

| 画面 | すること |
| --- | --- |
| [ホストの編集](docs/images/host-edit.svg) | 接続先・ユーザー名・タグ・グループ・パスワード・メモを登録します |
| [パスワードの入力](docs/images/password-prompt.svg) | パスワードをまだ保存していないホストに接続するときに出ます |
| [接続中のホストの詳細](docs/images/detail-connected.svg) | 緑の帯に、いつから何分つないでいるかが出ます |
| [ホスト一覧を開く](docs/images/unlock.svg) | 起動時のロックを使っているときに、起動すると出ます |
| [起動時のロックの設定](docs/images/startup-lock.svg) | 開け方 (Windows Hello・マスターパスワード) を選びます |
| [設定](docs/images/settings.svg) | 起動時のロック・本人確認の省略・パスワードの保管先 |
| [パスワードの保管先](docs/images/settings-connection.svg) | 内蔵 (Windows Hello) か KeePassXC かを選びます |
| [グループ](docs/images/groups.svg) | グループは 2 段まで。色と接続の設定も決めます |
| [タグの色](docs/images/tag-colors.svg) | タグごとに色を決めます。色つきは 1 ホスト 2 個まで |
| [接続せずに開いたセッションのウィンドウ](docs/images/session-empty.svg) | 左のツリーから接続先をダブルクリックして接続します |
| [ホストの右クリックのメニュー](docs/images/host-menu.svg) | 切断やお気に入りを選べます。お気に入りはツリーのいちばん上にまとまります |
| [コマンド入力欄](docs/images/command-bar.svg) | ショートカットで出して、接続や切断をキーボードで行います。セッションの一覧もここに出ます |
| [アプリだけ接続](docs/images/app-only.svg) | 接続先のアプリだけを、手元のデスクトップに普通の窓で出します |
| [ツリーをたたんだ形](docs/images/session-folded.svg) | 細い帯に接続中のホストの色が並び、押すとそのタブに切り替わります |
| [バックアップ](docs/images/export.svg) | 種類・暗号化・パスワードを入れるかを選びます |
| [バックアップから戻す](docs/images/import.svg) | 重なったホストをどうするかを選んで戻します |
| [接続ログ](docs/images/log-viewer.svg) | 期間と条件で絞り込み、行をコピーできます |

画面ごとの使い方は[使い方のページ](docs/guide.md)にあります。図は説明のための絵で、文字の形や幅は実際の画面と少し違うことがあります。

</details>

## 使い方

- **できることの紹介:** [日本語](docs/features.md) ・ [English](docs/features.en.md)
- **絵で見る使い方 (入手から切断まで):** [日本語](docs/getting-started.md) ・ [English](docs/getting-started.en.md)
- **使い方 (すべての画面と設定・注意事項):** [日本語](docs/guide.md) ・ [English](docs/guide.en.md) ・ [やさしい にほんご](docs/guide.easy-ja.md)

> [!IMPORTANT]
> **前提:** Windows 11 (x64) で、Windows Hello (顔・指紋・PIN) のどれか 1 つ以上を有効にしておいてください (設定 → アカウント → サインイン オプション)。Windows Hello を使えない PC (Hello を設定していない Windows Server など) では、パスワードは保存できず、接続のたびに入力します (前に保存したパスワードも取り出せません)。

1. GitHub の [Releases](https://github.com/shimesaba-type0/howdy-rdp/releases) で最新のリリース (v1.0.0 から) を開き、**Assets** の zip (`howdy-rdp-<バージョン>-win-x64.zip`、例: `howdy-rdp-1.0.0-win-x64.zip`) をダウンロードします。中身は `howdy-rdp.exe`・`LICENSE`・`README.md` です。
   - 開発中の版 (リリース前のもの) は、**Actions** → **build** の実行の **Artifacts** (`howdy-rdp-<次の版>-dev.<番号>-win-x64`、例: `howdy-rdp-1.2.0-dev.90-win-x64`) から入手できます。GitHub へのサインインが要り、一定の日数で消えます。
2. （任意）GitHub で公開しているファイルと同じかを確かめます。ダウンロードしたフォルダーで PowerShell を開き、`(Get-FileHash .\howdy-rdp-1.0.0-win-x64.zip -Algorithm SHA256).Hash` を実行して (ファイル名はダウンロードしたものに合わせます) 値をコピーし、リリースページを開いてブラウザーの検索 (Ctrl+F) に貼り付けます。本文の「SHA256 (howdy-rdp-1.0.0-win-x64.zip)」に当たれば同じです。PowerShell だけで比べる方法は[使い方](docs/guide.md#入手と起動)にあります。
3. zip を右クリック →「すべて展開」で、好きなフォルダーに展開します (例: `ドキュメント\howdy-rdp`)。インストールは要りません。
   - 設定とホスト一覧は `%APPDATA%\howdy-rdp\` にあるので、展開先を移しても、新しい版の exe に置き換えても消えません。
4. 展開したフォルダーの `howdy-rdp.exe` を実行します (.NET ランタイム込みの 1 ファイル)。バージョンはホスト一覧のタイトルにも出ます。どのコミットのビルドかは、exe のプロパティ (詳細) の製品バージョンと接続ログに残ります。
   - 署名していない exe なので、初回は SmartScreen の「Windows によって PC が保護されました」が出ます。「詳細情報」→「実行」で起動します。
5. 「追加」でホストを登録します。保管先が「内蔵」(既定) なら、パスワードを入れて保存すると Windows Hello の確認が出ます。

## データの置き場所

`%APPDATA%\howdy-rdp\`

| ファイル | 中身 |
| --- | --- |
| `hosts.json` | ホスト一覧とグループ、タグ、色、メモ、接続の設定、アプリの一覧、お気に入り (パスワードは含まない)。KeePassXC を使っていれば、関連付けの鍵 (DPAPI で暗号化)。起動時のロックがオンなら、まるごと暗号化してある |
| `settings.json` | 設定 (Hello の省略、接続の既定の設定、見た目、ショートカット、ログの設定、ホスト一覧の位置など)。平文。接続先は入らない |
| `vault.json` | 内蔵の保管庫。ホストごとに AES-256-GCM で暗号化したパスワード (見出しはホスト ID だけ) |
| `hosts-locked-日付-時刻.json` | 起動時のロックを開けずに「空の一覧で起動」したときに残す、ロックしたホスト一覧 (暗号化のまま) |
| `logs\connections-YYYY-MM.jsonl` | 接続ログ。1 行 1 件、月ごとに 1 ファイル。パスワードは書かない。保存先とファイル名は設定で変えられる。起動時のロック中は接続先を書かずホスト ID だけ ([docs/connection-log.md](docs/connection-log.md)) |

Windows Hello の鍵は `howdy-rdp-vault-v1` という名前で、ユーザーと PC ごとに作られます。Windows の再インストールや Hello・PIN のリセットで鍵が消えると、内蔵のパスワードは戻せません (設定の「鍵を作り直す」で入れ直します)。

## 内蔵の保管庫のしくみ

1. 保管庫ごとの乱数 (salt) と決まった文字列を、Windows Hello の鍵 (`KeyCredentialManager`) で署名する。ここで Hello の確認が出る
2. 署名から HKDF-SHA256 で 256 bit の鍵を作る (RSA PKCS#1 v1.5 の署名は同じ入力なら毎回同じになる前提)
3. その鍵で、選んだホストのパスワードだけを AES-256-GCM で復号する。ホストの Id を AAD に入れ、別のホストの欄に差し替えられても復号できないようにしている
4. 鍵とパスワードはメモリから消す (省略時間を設定したときだけ、その間は鍵をメモリに置く)

Windows 標準の暗号化 (DPAPI) の前に Hello を出すだけの方法は使っていません。同じユーザーで動く別のプログラムなら Hello を通らずに復号できてしまうためです。

## KeePassXC からの取り出しのしくみ

- KeePassXC の「ブラウザー統合」と[同じプロトコル](https://github.com/keepassxreboot/keepassxc-browser/blob/develop/keepassxc-protocol.md)で、名前付きパイプに直接つなぎます。つなぐ前に、パイプの持ち主が自分のユーザーかを確かめます。
- 通信は NaCl の crypto_box (X25519・XSalsa20・Poly1305) で暗号化します。.NET にないので、[BouncyCastle.Cryptography](https://www.bouncycastle.org/csharp/) (MIT) を使っています。
- 取り出したパスワードはファイルに書かず、RDP コントロールに直接わたします。
- 関連付けの鍵は DPAPI で暗号化して `hosts.json` に置きます。同じユーザーで動く別のプログラムからは守れないので、起動時のロックと一緒に使うのがおすすめです (ホスト一覧と一緒に暗号化します)。

## 開発

```
src/HowdyRdp.Core        OS に依存しない部分 (ホスト一覧、保管庫の暗号化、保管先、接続までの流れ、接続ログ、バックアップ)。Linux でもビルドとテストができる
src/HowdyRdp.App         WinForms の画面、RDP ActiveX、Windows Hello
tests/HowdyRdp.Core.Tests
```

- .NET 10 SDK を使います。
- テスト: `dotnet test tests/HowdyRdp.Core.Tests`
- RDP ActiveX の相互運用 (`COMReference`) は Visual Studio の `MSBuild.exe` でしかビルドできません。Windows 以外で `dotnet build` すると、RDP 部分を外したものができます (`NO_RDP_COM`)。配布用の exe は GitHub Actions (`.github/workflows/build.yml`) で作ります。
- テストやサンプルに本物のホスト名・パスワード・鍵を入れないでください (`example.invalid` などを使う)。
- 画面の図 (`docs/images/*.svg`) は、`python3 docs/images/src/make_screens.py` で作り直します ([docs/images/src/README.md](docs/images/src/README.md))。

脆弱性の報告は [SECURITY.md](SECURITY.md) を見てください。

## ライセンス

[MIT](LICENSE)

`howdy-rdp.exe` には BouncyCastle.Cryptography が入っています。

<details>
<summary>BouncyCastle.Cryptography のライセンス (MIT)</summary>

Copyright (c) 2000-2026 The Legion of the Bouncy Castle Inc. (https://www.bouncycastle.org).

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sub license, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

</details>

## 今後の更新案

決まったことと、まだ検討中のことを分けて書いています。

### v1 (いま)

v1 に入っている機能です。

- **パスワードの保存と取り出し:** Windows Hello の鍵で暗号化して保存し、接続のたびに Hello で確認して取り出します (「N 分は省略」も選べます)。
- **KeePassXC から取り出す (1.2.0 から):** 内蔵に保存するかわりに、KeePassXC のエントリ (URL が `rdp://ホスト名`) からパスワードを取り出して接続できます。全体・グループ・ホストで選べます ([使い方](docs/guide.md#keepassxc-を使う))。
- **ホスト一覧:** 左に一覧、右に選んだホストの詳細と「接続」ボタン。タグ (色付きは 1 ホストに 2 つまで)、グループ (2 階層まで)、色、メモ、検索、お気に入り。右クリックから切断やサインアウト (アプリだけ接続のとき) もできます。列と詳細の幅はドラッグで変えられます。上下の帯はすりガラスです (使わないようにもできます)。
- **タブで接続:** 別のウィンドウにタブで開きます。タブの切り離し・戻し、接続中のホストを開くと今のタブに切り替え。
- **接続先のツリー:** 接続したウィンドウの左に、グループとホストを線でつないだツリーを出し、そこからも接続できます。お気に入りはいちばん上にまとまります。接続せずに、先にウィンドウだけを開くこともできます。
- **アプリだけ接続:** 接続先のアプリだけを、手元のデスクトップに普通の窓で開きます (Windows の RemoteApp)。接続先の PC に設定を一度入れて使います。
- **グループの接続の設定:** グループにも接続の設定 (画面の大きさ・音・クリップボードなど) を持たせ、中のグループとホストが受け継ぎます。受け継がないグループやホストは、自分だけの設定にできます。
- **コマンド入力欄とセッション一覧:** ショートカットで入力欄を出し、`connect jump01` のように打って接続・切断などをします。`connect jump01 /admin` なら、`mstsc /admin` と同じ管理用セッションで接続します (1.2.0 から)。開いているセッションの一覧も出せます。
- **起動時のロック:** ホスト一覧をまるごと暗号化し、Hello かマスターパスワードで開きます。
- **バックアップ:** すべて・ホスト一覧だけ・設定だけ。パスフレーズか Hello で暗号化できます。
- **接続ログとログビューアー。**

v1.0.0 から、GitHub の Releases に zip (`howdy-rdp-<バージョン>-win-x64.zip`) で置きます。

### 検討中

- **メイン画面:** タグを何個・何文字まで見せるか (今は列の幅に入るぶんだけ出し、残りは「+N」)。グループとホストの色の付け方の見直し。
- **セッションのウィンドウの枠なし (D 案):** OS のタイトル バーをやめて、つまみをタイトルの代わりにする。v2 の候補です。
- **画面の共有:** まず見るだけ (操作はしない) から。
- **画面の分割表示。**

### 作らないこと

- **経路 (VPN・SSH トンネル):** WireGuard など、ツールの外で用意します。howdy-rdp は「パスワードを安全に保存して、安全に取り出して RDP する」ことに絞ります。
- **証明書のピン留め:** mstsc と同じく、Windows が覚える仕組みを使います。
- **外から操作する API (HTTP・コマンドライン)。**
- **KeePassXC 以外のパスワード マネージャーとの連携 (1Password・Bitwarden など):** 手元で検証できないため作りません。連携の PR は受け付けます。
