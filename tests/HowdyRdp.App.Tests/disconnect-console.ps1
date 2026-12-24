# GitHub Actions の Windows 11 で、画面のほうのユーザー (このジョブを動かしているユーザー) を切断する。
# Windows 11 は同時に 1 人しか使えないので、こうしないとテスト用のユーザーで接続できない。
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'これは GitHub Actions の使い捨ての Windows 専用です。手元の PC では動かしません。'
}

# 自動サインインが入ったままだと、切断してもすぐに画面へ戻るので、止めておく。
foreach ($name in 'AutoAdminLogon', 'ForceAutoLogon') {
    Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' $name '0'
}

tsdiscon (Get-Process -Id $PID).SessionId
if ($LASTEXITCODE -ne 0) { throw "tsdiscon が失敗しました ($LASTEXITCODE)" }
foreach ($i in 1..20) {
    Start-Sleep 1
    # 画面 (console) に出ているユーザーがいなくなれば終わり
    if (-not (query session | Select-String "\s$([regex]::Escape($env:USERNAME))\s+\d+\s+Active")) {
        query session
        exit 0 # query session は、うまくいっても 1 を返す
    }
}
query session
throw '画面のほうのユーザーを切断できませんでした。'
