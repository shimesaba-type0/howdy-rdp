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
Report '1-active'
Front $back.Handle
[void][W]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, 0, 0, 0x13)
Wait 800; Report '2-inactive'
Front $h
(Find $ae::NameProperty 'すりガラス').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Wait 800
Report '3-off'
Stop-Process $p.Id
$back.Close()
