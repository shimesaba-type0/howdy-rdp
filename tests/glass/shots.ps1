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
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("dwmapi.dll")] public static extern int DwmIsCompositionEnabled(out bool on);
}
'@
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class Glass {
  static int[] Read(string path, out int w, out int h) {
    using (var b = new Bitmap(path)) { w = b.Width; h = b.Height;
      var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
      var a = new int[w * h]; Marshal.Copy(d.Scan0, a, 0, a.Length); b.UnlockBits(d); return a; } }
  // いつもの絵 c が、うしろの色 back の上でガラスに載るとどう見えるはずか (GlassBuffer.ToGlass と同じ式)
  static int[] Expect(int c, int back) {
    int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255, m = Math.Min(r, Math.Min(g, b));
    double v = Math.Max(0, Math.Min(1, ((Math.Max(r, Math.Max(g, b)) - m) / 255.0 - 0.10) / 0.20)); v = v * v * (3 - 2 * v);
    double lost = m * 0.45 * (1 - v), add = lost * back / 255.0 - lost;
    return new[] { (int)Math.Round(r + add), (int)Math.Round(g + add), (int)Math.Round(b + add) }; }
  public static string Compare(string glass, string plain, int back, int left, int top, int right, int bottom, out double bad) {
    int w, h; var a = Read(glass, out w, out h); var p = Read(plain, out w, out h);
    int n = 0, wrong = 0, l = 9999, t = 9999, rr = -1, bb = -1, worst = 0;
    for (int y = top; y < bottom; y++) for (int x = left; x < right; x++) { n++;
      var e = Expect(p[y * w + x], back); int c = a[y * w + x];
      int d = Math.Max(Math.Abs(((c >> 16) & 255) - e[0]), Math.Max(Math.Abs(((c >> 8) & 255) - e[1]), Math.Abs((c & 255) - e[2])));
      if (d > worst) worst = d;
      if (d > 6) { wrong++; if (x < l) l = x; if (x > rr) rr = x; if (y < t) t = y; if (y > bb) bb = y; } }
    bad = 100.0 * wrong / n;
    return string.Format("{0} px, wrong {1} ({2:0.000}%), worst {3}, box {4},{5}-{6},{7}", n, wrong, bad, worst, l, t, rr, bb); }
}
'@
# 見本のホスト (架空のもの)
$data = Join-Path $env:APPDATA 'howdy-rdp'; New-Item -ItemType Directory -Force $data | Out-Null
$g1 = [Guid]::NewGuid(); $g2 = [Guid]::NewGuid()
$apps = @(@{ Id = [Guid]::NewGuid(); Name = 'Notepad'; Path = 'notepad.exe' })
@{ Version = 2
   Groups = @(@{ Id = $g1; Name = '本社'; Color = '#C5DAF7' }, @{ Id = $g2; Name = '支店'; Color = '#C5F7D1' })
   Hosts = @(
     @{ Id = [Guid]::NewGuid(); DisplayName = 'web01'; HostName = '192.0.2.10'; UserName = 'EXAMPLE\admin'; GroupId = $g1; Tags = @('本番', 'AD'); Notes = "社内ポータル`r`n再起動は 22 時以降"; Favorite = $true; Apps = $apps },
     @{ Id = [Guid]::NewGuid(); DisplayName = 'test-win11'; HostName = '198.51.100.21'; GroupId = $g1; Tags = @('開発') },
     @{ Id = [Guid]::NewGuid(); DisplayName = 'jump01'; HostName = 'jump.example'; Port = 13389; GroupId = $g2; Tags = @('本番', '監視'); Notes = '踏み台' },
     @{ Id = [Guid]::NewGuid(); DisplayName = 'home-pc'; HostName = '192.0.2.50'; Tags = @(); Notes = '自宅の PC' })
   TagColors = @(@{ Name = '本番'; Color = '#E48E8B' }, @{ Name = '開発'; Color = '#E4DB8B' }, @{ Name = 'AD'; Color = '#DCC5F7' })
} | ConvertTo-Json -Depth 6 | ForEach-Object { [IO.File]::WriteAllText((Join-Path $data 'hosts.json'), $_, (New-Object Text.UTF8Encoding $false)) }
[void][W]::SetProcessDPIAware()
[void][W]::SetCursorPos(5, 5)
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
function Look { $root.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition $ae::ControlTypeProperty, ([System.Windows.Automation.ControlType]::Button))) | Where-Object { $_.Current.Name -like '見た目*' } | Select-Object -First 1 }
function Next([string]$want) { (Look).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Wait 900; Check ((Look).Current.Name -eq "見た目: $want") "ボタンで「$want」に切り替わる" }
function SameLook([string]$glass, [string]$plain, [string]$what) {
  $w = $root.Current.BoundingRectangle; $s1 = $status.Current.BoundingRectangle; $s2 = $search.Current.BoundingRectangle
  $img = [System.Drawing.Bitmap]::FromFile((Join-Path $Out "$glass.png")); $behind = $img.GetPixel(400, 68).R; $img.Dispose()
  $bad = 0.0
  $text = [Glass]::Compare((Join-Path $Out "$glass.png"), (Join-Path $Out "$plain.png"), $behind, [int]$s1.X + 1, [int]$s2.Bottom + 6, [int]$s1.Right - 17, [int]$s1.Y - 1, [ref]$bad)
  Check ($bad -lt 0.05) "$what (うしろの色 $behind): $text"
  # 詳細のスクロール バーは Windows が描くので、不透明のまま、いつもと同じに見えるはず
  $text = [Glass]::Compare((Join-Path $Out "$glass.png"), (Join-Path $Out "$plain.png"), 255, [int]$s1.Right - 17, [int]$s2.Bottom + 44, [int]$s1.Right - 1, [int]$s1.Y - 48, [ref]$bad)
  Check ($bad -lt 0.05) "全面: スクロール バーは、いつもと同じ: $text"
}
Check ((Look).Current.Name -eq '見た目: 全面') '起動したときは全面'
$list = Find $ae::ControlTypeProperty ([System.Windows.Automation.ControlType]::List)
$list.SetFocus(); Wait 300
[System.Windows.Forms.SendKeys]::SendWait('{DOWN}'); Wait 700
(Shot '1-full').Dispose()
# 検索の欄 (全面のとき)
$search.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('web01'); Wait 700
Report '2-full-search'
[System.Windows.Forms.SendKeys]::SendWait('^a{DEL}'); Wait 500
$list.SetFocus(); Wait 700
(Shot '3-full-again').Dispose()

Next '枠だけ'
(Shot '4-bands').Dispose()
$b1 = [System.Drawing.Bitmap]::FromFile((Join-Path $Out '4-bands.png'))
$title = $b1.GetPixel(700, 68); $tool = $b1.GetPixel(720, [int]($sr.Y - 2)); $stat = $b1.GetPixel(800, [int]$st.Y + 1)
Check ($title -eq $tool -and $title -eq $stat) 'タイトル バー・ツールバー・下の帯が、同じ素材の色になっている'
Next 'いつもの'
(Shot '5-off').Dispose()
$b3 = [System.Drawing.Bitmap]::FromFile((Join-Path $Out '5-off.png'))
foreach ($i in $items) {
  $a = Ink $b1 $i.R; $c = Ink $b3 $i.R
  Check ($a[0] -gt 5 -and [Math]::Abs($a[1] - $c[1]) -le 6 -and [Math]::Abs($a[2] - $c[2]) -le 6) "文字: $($i.Name)  ガラス $($a -join '/')  いつも $($c -join '/')"
}
SameLook '3-full-again' '5-off' '全面: 一覧と詳細の文字・色・ボタンが、いつもの絵どおりにガラスに載っている'
$bad = 0.0
$t = [Glass]::Compare((Join-Path $Out '4-bands.png'), (Join-Path $Out '5-off.png'), 255, [int]$st.X + 1, [int]$sr.Bottom + 6, [int]$st.Right - 1, [int]$st.Y - 1, [ref]$bad)
Check ($bad -lt 0.05) "枠だけ: 一覧と詳細は、いつもとまったく同じ: $t"

# 幅と高さを変え、行を選び直してから、もう一度比べる
Next '全面'
[void][W]::SetWindowPos($h, [IntPtr]::Zero, 20, 60, 760, 420, 0); Wait 900
$list.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('{DOWN}{DOWN}'); Wait 900
(Shot '6-full-narrow').Dispose()
Next '枠だけ'; Next 'いつもの'
(Shot '7-off-narrow').Dispose()
SameLook '6-full-narrow' '7-off-narrow' '全面: 大きさを変えて行を選び直しても、ガラスに載っている'
Check (-not $p.HasExited) 'アプリは動いたまま'
Stop-Process $p.Id
$back.Close()
if ($fail.Count) { throw "$($fail.Count) 件が合いませんでした" }
