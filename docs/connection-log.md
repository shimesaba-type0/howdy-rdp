# 接続ログ

howdy-rdp は、いつ・どこに接続し・いつ切断したかを自動で記録します。

- 場所: `%APPDATA%\howdy-rdp\logs\connections-YYYY-MM.jsonl` (月ごとに 1 ファイル。設定の「ログのフォルダーを開く」で開けます)
- 形式: JSON Lines (1 行 1 件、UTF-8)
- パスワードは書きません。消すときはファイルをそのまま消してかまいません。

## 項目

| 項目 | 中身 |
| --- | --- |
| `time` | 時刻 (タイムゾーン付き) |
| `event` | 出来事 (下の表) |
| `connectionId` | 1 回の接続の ID。同じ接続の行 (connecting → connected → disconnected など) を結ぶ |
| `hostId` / `host` / `hostName` / `port` / `userName` | 接続先 (表示名、ホスト名、ポート、ユーザー名) |
| `source` | パスワードの保管先 (`BuiltIn` / `KeePassXc`) |
| `reason` | RDP コントロールの切断理由のコード |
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

## 例

```json
{"time":"2026-12-04T11:20:01.123+09:00","event":"connecting","connectionId":"…","hostId":"…","host":"検証用","hostName":"host.example.invalid","port":3389,"userName":"EXAMPLE\\user","source":"BuiltIn","appVersion":"0.1.11+abc1234…"}
{"time":"2026-12-04T11:20:04.456+09:00","event":"connected","connectionId":"…", …}
{"time":"2026-12-04T11:52:10.789+09:00","event":"closed","connectionId":"…","message":"タブやウィンドウを閉じて切断しました。","durationSeconds":1926, …}
```
