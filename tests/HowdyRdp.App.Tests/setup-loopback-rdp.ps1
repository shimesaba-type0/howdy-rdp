# GitHub Actions の使い捨ての Windows を、自分自身 (127.0.0.2 と 127.0.0.3) へ RDP でつながるようにする。
# ユーザーを作り、リモート デスクトップを有効にするので、手元の PC では動かさない。
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'これは GitHub Actions の使い捨ての Windows 専用です。手元の PC では動かしません。'
}

# テスト用のユーザー 2 人。パスワードは毎回その場で作り、ログには出さない。
$password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) + 'aA1!'
"::add-mask::$password"
$secure = ConvertTo-SecureString $password -AsPlainText -Force
foreach ($n in 1, 2) {
    New-LocalUser -Name "howdy$n" -Password $secure -PasswordNeverExpires -AccountNeverExpires | Out-Null
    Add-LocalGroupMember -SID 'S-1-5-32-555' -Member "howdy$n"   # Remote Desktop Users
}

# リモート デスクトップを有効にする。ファイアウォールは開けない (同じ PC の中からだけ使う)。
Set-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server' fDenyTSConnections 0

# アプリだけ接続を受け付ける設定。使い方で案内しているコマンドと同じもの。
reg add 'HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList' /v fDisabledAllowList /t REG_DWORD /d 1 /f | Out-Null

# 初めてのサインインで出る「プライバシー設定」と動く絵を出さない (アプリの窓の前に出て止まるため)。
reg add 'HKLM\SOFTWARE\Policies\Microsoft\Windows\OOBE' /v DisablePrivacyExperience /t REG_DWORD /d 1 /f | Out-Null
reg add 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' /v EnableFirstLogonAnimation /t REG_DWORD /d 0 /f | Out-Null

Restart-Service TermService -Force
$listening = $false
foreach ($i in 1..30) {
    if (Get-NetTCPConnection -LocalPort 3389 -State Listen -ErrorAction SilentlyContinue) { $listening = $true; break }
    Start-Sleep 1
}
if (-not $listening) { throw 'リモート デスクトップ (3389) が受け付けを始めませんでした。' }

# 接続先の証明書は自分で作ったものなので、ふつうは確認の画面が出る。
# 「今後確認しない」を選んだのと同じように、この証明書を覚えさせておく。
$thumb = (Get-CimInstance -Namespace root\cimv2\TerminalServices -ClassName Win32_TSGeneralSetting -Filter "TerminalName='RDP-Tcp'").SSLCertificateSHA1Hash
"証明書: $thumb"
foreach ($address in '127.0.0.2', '127.0.0.3') {
    $key = "HKCU:\Software\Microsoft\Terminal Server Client\Servers\$address"
    New-Item $key -Force | Out-Null
    New-ItemProperty $key -Name CertHash -PropertyType Binary -Value ([Convert]::FromHexString($thumb)) -Force | Out-Null
}

# 1920 × 1080 にする (既定の 1024 × 768 では、セッションのウィンドウが入らない)。
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class Display {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DevMode {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency, ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DevMode m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettings(ref DevMode m, int flags);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int value, IntPtr data, int flags);
    // 窓を引いている途中も、中身を描く (Windows 11 の既定と同じ。サーバーの既定は、線だけ)
    public static bool DragFullWindows() { return SystemParametersInfo(0x0025, 1, IntPtr.Zero, 3); }
    public static string Set(int w, int h) {
        var m = new DevMode(); m.Size = (short)Marshal.SizeOf(typeof(DevMode));
        if (!EnumDisplaySettings(null, -1, ref m)) return "画面の設定を読めませんでした";
        var before = m.PelsWidth + "x" + m.PelsHeight;
        m.PelsWidth = w; m.PelsHeight = h; m.Fields = 0x80000 | 0x100000;
        return before + " -> " + w + "x" + h + ": " + ChangeDisplaySettings(ref m, 1);
    }
}
'@
"画面: $([Display]::Set(1920, 1080)) (0 なら成功)"
"窓の中身を描きながら動かす: $([Display]::DragFullWindows())"

$app = "$env:SystemRoot\System32\charmap.exe"
if (-not (Test-Path $app)) { $app = "$env:SystemRoot\System32\notepad.exe" }
"アプリ: $app"

@"
HOWDY_RDP_TEST_PASSWORD=$password
HOWDY_RDP_TEST_USER_PREFIX=$env:COMPUTERNAME\howdy
HOWDY_RDP_TEST_APP=$app
"@ | Out-File -FilePath $env:GITHUB_ENV -Append -Encoding utf8
