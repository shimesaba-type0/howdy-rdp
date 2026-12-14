# 試作: アプリだけ接続 (RemoteApp) を試す exe

Issue #15 の下調べ用。**main にはマージしない**ブランチにだけ置く。

今の RDP ActiveX (MsRdpClient9NotSafeForScripting) の RemoteApp モードで、
リモートのアプリの窓が出るのか、黒い画面になるのかを実機で確かめるためのもの。

- `src/` ... 試作の exe (remoteapp-probe.exe)。起きたイベントと窓をログに出すだけ。パスワードは保存しない
- `target/1-apply-on-target.reg` ... 接続される側に入れる設定 (許可リストにキーを 2 つ足すだけ)
- `target/2-undo.reg` ... その 2 つのキーを消す
- `target/HOWTO.txt` ... 試し方と、レジストリで変わるところ

ビルドは Actions の build で、`remoteapp-probe-<版>-win-x64` という Artifact になる。
