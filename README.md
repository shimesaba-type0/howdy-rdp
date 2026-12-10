# howdy-rdp

接続のたびに Windows Hello で本人確認してから RDP する、Windows 11 向けのリモートデスクトップ クライアントです。

> パスワードを安全に保存して、安全に取り出して RDP するだけ。

**使い方:** [日本語](docs/guide.md) ・ [English](docs/guide.en.md) ・ [やさしい にほんご](docs/guide.easy-ja.md)

- パスワードは Windows の資格情報マネージャーに入れません。`.rdp` をダブルクリックして Hello を素通りされないようにするためです。
- 内蔵の保管庫は、Windows Hello の鍵 (秘密鍵は TPM の中) で作った署名から暗号化の鍵を作ります。Hello を通らないと復号できません。
- 取り出したパスワードは RDP コントロール (Windows 標準の RDP ActiveX) に直接渡し、ファイルには書きません。

> [!IMPORTANT]
> 内蔵の保管庫はこの PC の TPM に縛られています。PC の故障や買い替え、Windows の再インストール、Hello・PIN のリセットで取り出せなくなります。
> 元のパスワードは KeePassXC などのパスワード マネージャーにも必ず保管してください。内蔵は、毎回の接続を Hello で守るための「この PC 用の控え」です。
> (KeePassXC から直接取り出す連携は、v1 の後に作る予定です。)

## 使い方

できること・画面ごとの使い方・注意事項は、使い方のページにまとめています: [日本語](docs/guide.md) ・ [English](docs/guide.en.md) ・ [やさしい にほんご](docs/guide.easy-ja.md)

1. GitHub の [Releases](https://github.com/shimesaba-type0/howdy-rdp/releases) で最新のリリース (v1.0.0 から) を開き、**Assets** の `howdy-rdp.exe` と `SHA256SUMS.txt` をダウンロードします。バージョンはホスト一覧のタイトルにも出ます。どのコミットのビルドかは、exe のプロパティ (詳細) の製品バージョンと接続ログに残ります。
   - 開発中の版 (リリース前のもの) は、**Actions** → **build** の実行の **Artifacts** (`howdy-rdp-0.1.<番号>-win-x64`) から入手できます。GitHub へのサインインが要り、一定の日数で消えます。
2. `howdy-rdp.exe` を実行します。インストールは要りません (.NET ランタイム込みの 1 ファイル)。
   - 署名していない exe なので、初回は SmartScreen の警告が出ます。
   - `SHA256SUMS.txt` でファイルが壊れていないか確かめられます。
3. 「追加」でホストを登録します。保管先が「内蔵」なら、パスワードを入れて保存すると Windows Hello の確認が出ます。

必要なもの: Windows 11 (x64)、Windows Hello (顔・指紋・PIN のどれか)。

## データの置き場所

`%APPDATA%\howdy-rdp\`

| ファイル | 中身 |
| --- | --- |
| `hosts.json` | ホスト一覧とグループ、色、メモ (パスワードは含まない)。起動時のロックがオンなら、まるごと暗号化してある |
| `settings.json` | 設定 (Hello の省略、接続の既定の設定、ログの設定、ホスト一覧の位置)。平文。接続先は入らない |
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

## 開発

```
src/HowdyRdp.Core        OS に依存しない部分 (ホスト一覧、保管庫の暗号化、保管先)。Linux でもビルドとテストができる
src/HowdyRdp.App         WinForms の画面、RDP ActiveX、Windows Hello
tests/HowdyRdp.Core.Tests
```

- .NET 10 SDK を使います。
- テスト: `dotnet test tests/HowdyRdp.Core.Tests`
- RDP ActiveX の相互運用 (`COMReference`) は Visual Studio の `MSBuild.exe` でしかビルドできません。Windows 以外で `dotnet build` すると、RDP 部分を外したものができます (`NO_RDP_COM`)。配布用の exe は GitHub Actions (`.github/workflows/build.yml`) で作ります。
- テストやサンプルに本物のホスト名・パスワード・鍵を入れないでください (`example.invalid` などを使う)。

脆弱性の報告は [SECURITY.md](SECURITY.md) を見てください。

## ライセンス

[MIT](LICENSE)

## 今後の更新案

決まったことと、まだ検討中のことを分けて書いています。順番は v1 → 中身の整理 → 見た目です。

### v1 (いま)

- 今の機能と起動時のロックで v1 にします。
- 実機での確認がすんだら、PR #1 をマージし、`v1.0.0` のタグを付けて、GitHub の Release に exe を置きます。

### v1 のあと (決まっていること)

- **中身の整理:** 接続までの流れ (Hello → パスワードの取り出し → 接続 → ログ) を、ホスト一覧の画面 (`MainForm`) から `HowdyRdp.Core` へ移します。テストしやすくするためです。
- **メイン画面の見た目 (C 案: 一覧 + 詳細):**
  - 左に一覧、右に選んだホストの詳細。詳細ではホスト名・ポート・ユーザーを目立たせ、その下に「接続」ボタン。
  - 同じホストでユーザーが違うものは、名前のすぐ後ろにユーザーのタグを出す。
  - 本番・検証などは自由なタグにする (例: 現地、検証、クローン、監視)。色付きのタグは 1 ホストに 2 つまで。
  - グループは 2 階層まで。
  - 接続中のホストをもう一度開くと、新しく接続せず、今のタブに切り替える。詳細には緑の帯で「接続中です。」と接続した時刻を出す。
- **KeePassXC 連携:** KeePassXC からパスワードを取り出す (ブラウザー連携のプロトコルで、`rdp://ホスト名` のエントリを探す)。

### 検討中

- **メイン画面:** タグを何個・何文字まで見せるか。グループとホストの色の付け方の見直し。
- **セッションのウィンドウの枠なし (D 案):** OS のタイトル バーをやめて、つまみをタイトルの代わりにする。v2 の候補です。
- **画面の共有:** まず見るだけ (操作はしない) から。
- **1Password・Bitwarden との連携。**
- **画面の分割表示。**

### 作らないこと

- **経路 (VPN・SSH トンネル):** WireGuard など、ツールの外で用意します。howdy-rdp は「パスワードを安全に保存して、安全に取り出して RDP する」ことに絞ります。
- **証明書のピン留め:** mstsc と同じく、Windows が覚える仕組みを使います。
- **外から操作する API (HTTP・コマンドライン)。**
