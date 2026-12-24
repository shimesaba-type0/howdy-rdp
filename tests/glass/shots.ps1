# [試作] すりガラスの帯を、本物の exe を動かして撮り、色と文字を確かめる。Windows PowerShell 5.1 で動かす。
#   shots.ps1 -Exe <howdy-rdp.exe> -Out <写真のフォルダー>
param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("dwmapi.dll")] public static extern int DwmIsCompositionEnabled(out bool on);
}
'@
[void][W]::SetProcessDPIAware()
New-Item -ItemType Directory -Force $Out | Out-Null
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
if (-not (Test-Path $key)) { New-Item $key -Force | Out-Null }
Set-ItemProperty $key EnableTransparency 1 -Type DWord
$on = $false; [void][W]::DwmIsCompositionEnabled([ref]$on)
"OS $([Environment]::OSVersion.Version)  DWM $on  screen $([System.Windows.Forms.SystemInformation]::PrimaryMonitorSize)"

function Wait([int]$ms) { $t = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $t) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20 } }
function Front([IntPtr]$h) {
  for ($i = 0; $i -lt 10 -and [W]::GetForegroundWindow() -ne $h; $i++) {
    [W]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [void][W]::SetForegroundWindow($h); [W]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero); Wait 300
  }
  Wait 1200
}
function Shot([string]$name) {
  $s = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize
  $b = New-Object System.Drawing.Bitmap $s.Width, $s.Height
  $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $s); $g.Dispose()
  $b.Save((Join-Path $Out "$name.png")); $b
}

# うしろに置く、左が赤・右が青の窓
$back = New-Object System.Windows.Forms.Form
$back.FormBorderStyle = 'None'; $back.StartPosition = 'Manual'; $back.Bounds = '0,0,1024,768'; $back.BackColor = 'Blue'; $back.ShowInTaskbar = $false
$red = New-Object System.Windows.Forms.Panel; $red.Bounds = '0,0,500,768'; $red.BackColor = 'Red'; $back.Controls.Add($red)
$back.Show(); Wait 500

$p = Start-Process $Exe -PassThru
for ($i = 0; $i -lt 60 -and $p.MainWindowHandle -eq [IntPtr]::Zero; $i++) { Wait 500; $p.Refresh() }
$h = $p.MainWindowHandle
if ($h -eq [IntPtr]::Zero) { throw 'ウィンドウが出ませんでした' }
[void][W]::SetWindowPos($h, [IntPtr]::Zero, 20, 60, 980, 520, 0)
Front $h
$ae = [System.Windows.Automation.AutomationElement]
$root = $ae::FromHandle($h)
function Find($prop, $value) { $root.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $prop, $value)) }
$search = Find $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::Edit)
$status = Find $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::StatusBar)
$search.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('web01'); Wait 800
$sr = $search.Current.BoundingRectangle; $st = $status.Current.BoundingRectangle
"title: $($root.Current.Name)  search: $sr  status: $st"

function Px($b, [int]$x, [int]$y) { $c = $b.GetPixel($x, $y); "$($c.R),$($c.G),$($c.B)" }
function Report([string]$name) {
  $b = Shot $name
  $ty = [int]($sr.Y - 2)
  "$name title L $(Px $b 300 68) R $(Px $b 700 68) | tool L $(Px $b 24 $ty) R $(Px $b 720 $ty) | list $(Px $b 300 400) | status L $(Px $b 24 ([int]$st.Y + 1)) R $(Px $b 800 ([int]$st.Y + 1))"
  # 検索の欄: いちばん暗い点と明るい点 (文字が抜けると暗い点がなくなる)
  $dark = 255; $light = 0
  for ($x = [int]$sr.X + 3; $x -lt $sr.X + 60; $x++) { for ($y = [int]$sr.Y + 3; $y -lt $sr.Bottom - 3; $y++) { $v = $b.GetPixel($x, $y).GetBrightness() * 255; if ($v -lt $dark) { $dark = $v }; if ($v -gt $light) { $light = $v } } }
  "$name search dark $([int]$dark) light $([int]$light)"
  $b.Dispose()
}

$fail = @()
function Check([bool]$ok, [string]$what) { "$(if ($ok) { 'ok  ' } else { 'NG  ' }) $what"; if (-not $ok) { $script:fail += $what } }
function Names($type) {
  $c = New-Object System.Windows.Automation.PropertyCondition $ae::ControlTypeProperty, $type
  $root.FindAll('Descendants', $c) | Where-Object { $_.Current.BoundingRectangle.Width -gt 0 -and -not $_.Current.IsOffscreen }
}
# 帯の部品ごとに、文字の画素 (地の色より十分暗い点) の数と左右の端を測る
function Ink($b, $r) {
  $left = 9999; $right = -1; $n = 0
  $base = $b.GetPixel([int]$r.X + 3, [int]$r.Y + 3).GetBrightness()
  for ($x = [int]$r.X + 3; $x -lt $r.Right - 3; $x++) { for ($y = [int]$r.Y + 3; $y -lt $r.Bottom - 3; $y++) {
    if ($base - $b.GetPixel($x, $y).GetBrightness() -gt 0.35) { $n++; if ($x -lt $left) { $left = $x }; if ($x -gt $right) { $right = $x } } } }
  , @($n, ($left - $r.X), ($r.Right - $right))
}
$items = @(Names ([System.Windows.Automation.ControlType]::Button)) + @(Names ([System.Windows.Automation.ControlType]::MenuItem)) + @(Names ([System.Windows.Automation.ControlType]::Text)) |
  Where-Object { $_.Current.Name -and (($_.Current.BoundingRectangle.Y -ge 90 -and $_.Current.BoundingRectangle.Bottom -le 126) -or $_.Current.BoundingRectangle.Y -ge $st.Y) } |
  ForEach-Object { [pscustomobject]@{ Name = $_.Current.Name; R = $_.Current.BoundingRectangle } }
"items: $($items.Count)"

Report '1-active'
$b1 = [System.Drawing.Bitmap]::FromFile((Join-Path $Out '1-active.png'))
$title = $b1.GetPixel(700, 68); $tool = $b1.GetPixel(720, [int]($sr.Y - 2)); $stat = $b1.GetPixel(800, [int]$st.Y + 1)
Check ($title -eq $tool -and $title -eq $stat) 'タイトル バー・ツールバー・下の帯が、同じ素材の色になっている'
Check ($b1.GetPixel(300, 400).ToArgb() -eq [System.Drawing.Color]::White.ToArgb()) '一覧は白いまま'

# ほかの窓を前に出す (howdy-rdp は見えるように、いちばん手前に固定してから)
[void][W]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x13)
Front $back.Handle
Report '2-inactive'
[void][W]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x13)
Front $h
(Find $ae::NameProperty 'すりガラス').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Wait 800
Report '3-off'
$b3 = [System.Drawing.Bitmap]::FromFile((Join-Path $Out '3-off.png'))
foreach ($i in $items) {
  $a = Ink $b1 $i.R; $c = Ink $b3 $i.R
  Check ($a[0] -gt 5 -and [Math]::Abs($a[1] - $c[1]) -le 6 -and [Math]::Abs($a[2] - $c[2]) -le 6) "文字: $($i.Name)  ガラス $($a -join '/')  いつも $($c -join '/')"
}

# もう一度ガラスにして、いちばん小さい幅と、検索の欄を見る
(Find $ae::NameProperty 'すりガラス').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Wait 500
[void][W]::SetWindowPos($h, [IntPtr]::Zero, 20, 60, 720, 420, 0); Wait 1000
$sr = $search.Current.BoundingRectangle; $st = $status.Current.BoundingRectangle
"narrow search: $sr status: $st"
$b4 = Shot '4-narrow'
Check ($b4.GetPixel(400, 68) -eq $b4.GetPixel(400, [int]$st.Y + 1)) '幅を変えたあとも、下の帯がガラス'
Check ($b4.GetPixel(300, 300).ToArgb() -eq [System.Drawing.Color]::White.ToArgb()) '幅を変えたあとも、一覧は白いまま'
$more = $root.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.BoundingRectangle.Y -ge 90 -and $_.Current.BoundingRectangle.Bottom -le 126 } | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName):$($_.Current.Name):$($_.Current.BoundingRectangle)" }
$more
Check (-not $p.HasExited) 'アプリは動いたまま'
Stop-Process $p.Id
$back.Close()
if ($fail.Count) { throw "$($fail.Count) 件が合いませんでした" }
