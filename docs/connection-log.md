# 接続ログ

howdy-rdp は、いつ・どこに接続し・いつ切断したかを自動で記録します。

- 場所: 既定は `%APPDATA%\howdy-rdp\logs\connections-YYYY-MM.jsonl` (月ごとに 1 ファイル)。設定の「ログ」タブで、保存先のフォルダーとファイル名の書式を変えられます。取らないようにもできます。
- 形式: JSON Lines (1 行 1 件、UTF-8)
- パスワードは書きません。消すときはファイルをそのまま消してかまいません。

## 起動時のロック中は、接続先を伏せる

起動時のロック ([startup-lock.md](startup-lock.md)) がオンの間は、ログから接続先が分からないようにします。

- 書かないもの: 表示名 (`host`)、ホスト名・アドレス (`hostName`)、ポート (`port`)、ユーザー名 (`userName`)。`message` の中にこれらがあれば「(伏せています)」に置き換えます。
- 残すもの: 時刻、出来事、成功か失敗か (`event`、`reason`、`logonFailure`)、接続の ID、ホスト ID (`hostId`)、つないでいた秒数。
- 伏せた行には `"targetHidden": true` が付きます。
- ファイル名の `&h` と `&n` はホスト ID の先頭 8 文字に、`&u` と `&p` は `-` になります。

どのホストかは、ホスト ID で照合します。ホスト ID は「ホストの編集」の下にあり (コピーもできます)、ホスト一覧の検索欄に先頭 4 文字以上を入れても探せます。一覧を開ける人だけが、ID から接続先を引けます。

ロックをオンにする前に書いた行は、そのまま残ります。気になるときは、そのファイルを消してください。

## ファイル名の書式

Tera Term と同じく、`%` で始まる記号は日時、`&` で始まる記号は接続先の情報になります。

| 記号 | 意味 |
| --- | --- |
| `%Y` / `%y` | 年 (4 桁 / 下 2 桁) |
| `%m` / `%d` | 月 / 日 |
| `%H` / `%M` / `%S` | 時 / 分 / 秒 |
| `&h` | ホスト名 (接続先) |
| `&n` | 表示名 |
| `&u` | ユーザー名 (接続に使う名前) |
| `&p` | ポート |
| `%%` / `&&` | `%` / `&` そのもの |

- 日時は、その接続を始めた時刻です。1 回の接続の行は、日付をまたいでも同じファイルに入ります。
- 書式に時・分・秒が入っていれば接続ごとに 1 ファイル、入っていなければ同じファイルに追記します。
- ファイル名に使えない文字 (`\ / : * ? " < > |`) は `_` に置き換えます。`\` も置き換えるので、保存先の外には書きません。
- 例: `&h-%Y-%m-%d_%H%M%S.jsonl` → `server01.example.local-2026-12-04_112001.jsonl`

## 項目

| 項目 | 中身 |
| --- | --- |
| `time` | 時刻 (タイムゾーン付き) |
| `event` | 出来事 (下の表) |
| `connectionId` | 1 回の接続の ID。同じ接続の行 (connecting → connected → disconnected など) を結ぶ |
| `hostId` | ホスト ID (ホストの編集画面に出ているもの) |
| `host` / `hostName` / `port` / `userName` | 接続先 (表示名、ホスト名、ポート、ユーザー名)。起動時のロック中は書かない |
| `targetHidden` | 起動時のロック中で、接続先を伏せた行なら `true` |
| `source` | パスワードの保管先 (`BuiltIn` / `KeePassXc`) |
| `reason` | RDP コントロールの切断理由のコード |
| `logonFailure` | ログオンの失敗の種類 (`WrongCredentials`: パスワードかユーザー名が違う、`LockedOut`: ロック、`PasswordExpired`: 期限切れか変更が必要、`AccountUnusable`: 無効など)。ログオンの失敗でなければ書かない |
| `message` | 画面に出した説明 |
| `durationSeconds` | ログオンしてから切断・終了するまでの秒数 |
| `appVersion` | howdy-rdp のバージョンとビルドしたコミット (`0.1.11+コミット`) |

## 出来事 (`event`)

| 値 | 意味 |
| --- | --- |
| `connecting` | パスワードを取り出して、接続を始めた |
| `connected` | リモートにログオンできた |
| `disconnected` | ログオンしたあとで切断された (自分で切断、相手側でログオフ、回線が切れた など) |
| `failed` | ログオンまで行かずに失敗した |
| `closed` | 接続中 (または接続の途中) にタブやウィンドウを閉じた |
| `credential_not_used` | 本人確認のキャンセルなどで、パスワードを取り出さなかった (接続はしていない) |
| `password_reentered` | ログオンに失敗したあと、セッションの画面の「ホストの設定を編集」からパスワードを変えた (内蔵に保存したかどうかを `message` に書く。パスワードは書かない) |

## 例

```json
{"time":"2026-12-04T11:20:01.123+09:00","event":"connecting","connectionId":"…","hostId":"…","host":"検証用","hostName":"host.example.invalid","port":3389,"userName":"EXAMPLE\\user","source":"BuiltIn","appVersion":"0.1.11+abc1234…"}
{"time":"2026-12-04T11:20:04.456+09:00","event":"connected","connectionId":"…", …}
{"time":"2026-12-04T11:52:10.789+09:00","event":"closed","connectionId":"…","message":"タブやウィンドウを閉じて切断しました。","durationSeconds":1926, …}
```

起動時のロック中:

```json
{"time":"2026-12-04T11:20:01.123+09:00","event":"connecting","connectionId":"…","hostId":"1a2b3c4d-…","source":"BuiltIn","targetHidden":true,"appVersion":"…"}
```
