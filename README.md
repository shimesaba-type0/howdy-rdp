# howdy-rdp

接続のたびに Windows Hello で本人確認してから RDP する、Windows 11 向けのリモートデスクトップ クライアントです。

> パスワードを安全に保存して、安全に取り出して RDP するだけ。

- パスワードは Windows の資格情報マネージャーに入れません。`.rdp` をダブルクリックして Hello を素通りされないようにするためです。
- 内蔵の保管庫は、Windows Hello の鍵 (秘密鍵は TPM の中) で作った署名から暗号化の鍵を作ります。Hello を通らないと復号できません。
- 取り出したパスワードは RDP コントロール (Windows 標準の RDP ActiveX) に直接渡し、ファイルには書きません。

> [!IMPORTANT]
> 内蔵の保管庫はこの PC の TPM に縛られています。PC の故障や買い替え、Windows の再インストール、Hello・PIN のリセットで取り出せなくなります。
> 元のパスワードは KeePassXC などのパスワード マネージャーにも必ず保管してください。内蔵は、毎回の接続を Hello で守るための「この PC 用の控え」です。
> (KeePassXC から直接取り出す連携は、v1 の後に作る予定です。)

## いまの状態 (v0.1、作り始め)

| 機能 | 状態 |
| --- | --- |
| ホスト一覧 (追加・編集・削除・検索、右クリックと F2 で編集) | 動く |
| RDP 接続 (ホスト一覧とは別のウィンドウにタブで開く、解像度はウィンドウに合わせる、切断と再接続) | 動く (実機で接続と、解像度がウィンドウに追いつくのを確認) |
| 接続の設定 (画面・ローカル リソース・エクスペリエンス。既定値とホストごとの上書き) | 作った (実機での確認待ち) |
| タブを別のウィンドウへ切り離す・戻す (接続したまま) | 作った (実機での確認待ち) |
| キーを送る (Ctrl+Alt+Del、Ctrl+Shift+Esc、Alt+Tab) | 動く (実機で確認) |
| 接続ログ (いつ・どこに接続し・いつ切断したか、JSON Lines) | 作った (実機での確認待ち) |
| 内蔵の保管庫 (Windows Hello で暗号化) | 動く (暗号化はテスト済み、Hello は実機で確認) |
| Hello の確認を N 分省略する設定 | 作った (既定は毎回確認。省略は接続のときだけで、パスワードの保存・変更は毎回確認。PC のロックで省略は解除) |
| ホストのグループ (開閉、追加・名前の変更・削除・並べ替え) と色分け (やわらかいおすすめの 24 色 + 任意の色、ホストの色がグループより優先) | 作った |
| ホストのメモ (複数行。ホスト一覧ではマウスを載せると出る) | 作った (実機での確認待ち) |
| 起動時のロック (ホスト一覧をまるごと暗号化し、起動時に Windows Hello かマスターパスワードで開く。既定はオフ。[docs/startup-lock.md](docs/startup-lock.md)) | 作った (実機での確認待ち) |
| ホスト一覧のエクスポートとインポート (ファイルはパスフレーズか Hello で暗号化もできる。パスワードは任意で、パスフレーズなら別の PC へも移せる。[docs/backup.md](docs/backup.md)) | 作った |
| KeePassXC 連携 | v1 の後 (保管先の選択肢からも外している) |
| 画面の分割表示 | 未実装 |
| 1Password / Bitwarden | 予定 (v1 のあと) |
| 証明書のピン留め、SSH トンネルなどの経路 | 作らない (経路は WireGuard などツールの外で) |

## 使い方

1. GitHub の **Actions** → **build** の最新の実行を開き、**Artifacts** の `howdy-rdp-0.1.<番号>-win-x64` をダウンロードして展開します。バージョンはホスト一覧のタイトルにも出ます。どのコミットのビルドかは、exe のプロパティ (詳細) の製品バージョンと接続ログに残ります。
2. `howdy-rdp.exe` を実行します。インストールは要りません (.NET ランタイム込みの 1 ファイル)。
   - 署名していない exe なので、初回は SmartScreen の警告が出ます。
   - `SHA256SUMS.txt` でファイルが壊れていないか確かめられます。
3. 「追加」でホストを登録します。保管先が「内蔵」なら、パスワードを入れて保存すると Windows Hello の確認が出ます。

必要なもの: Windows 10 2004 以降 / Windows 11 (x64)、Windows Hello (顔・指紋・PIN のどれか)。

## データの置き場所

`%APPDATA%\howdy-rdp\`

| ファイル | 中身 |
| --- | --- |
| `hosts.json` | ホスト一覧とグループ、色、メモ (パスワードは含まない)。起動時のロックがオンなら、まるごと暗号化してある |
| `settings.json` | 設定 (Hello の省略、接続の既定の設定、ホスト一覧の位置) |
| `vault.json` | 内蔵の保管庫。ホストごとに AES-256-GCM で暗号化したパスワード |
| `logs\connections-YYYY-MM.jsonl` | 接続ログ。1 行 1 件、月ごとに 1 ファイル。パスワードは書かない。保存先とファイル名は設定で変えられる ([docs/connection-log.md](docs/connection-log.md)) |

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
