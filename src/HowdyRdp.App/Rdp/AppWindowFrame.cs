using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HowdyRdp.App.Rdp;

/// <summary>
/// アプリだけ接続で出たリモートのアプリの窓に重ねる、ホストの色の細い枠。
/// リモートのアプリの窓は、タイトル バーと枠を接続先が描くので、Windows の枠の色 (DWM) が効かない。
/// そこで、窓の縁の内側に、色の付いた枠だけの窓を重ねて、窓に合わせて動かす。
/// 枠はクリックを通す (下のアプリの窓の大きさを変えたりできる)。
/// 枠は窓に「持たれた」窓にするので、窓より前に出て、窓が最小化されると一緒に隠れる。
/// </summary>
internal sealed class AppWindowFrame : Form
{
    private const int Thickness = 3;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int GwlpHwndParent = -8;
    private const uint LwaAlpha = 0x2;
    private const int DwmwaExtendedFrameBounds = 9;
    private const uint GwHwndPrev = 3;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;

    private Rectangle _bounds;
    private bool _shown;

    public AppWindowFrame(IntPtr target, Color color)
    {
        Target = target;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = color;
        Text = "";
    }

    /// <summary>枠を付けているリモートのアプリの窓。</summary>
    public IntPtr Target { get; }

    /// <summary>リモートのアプリの窓がまだあるか。なくなったら枠は要らない。</summary>
    public bool TargetAlive => IsWindow(Target);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate;
            return cp;
        }
    }

    public void SetColor(Color color)
    {
        if (BackColor != color)
        {
            BackColor = color;
            Invalidate();
        }
    }

    /// <summary>リモートのアプリの窓に合わせて、枠を動かす・隠す。</summary>
    public void Follow()
    {
        if (IsDisposed || !TargetAlive)
        {
            return;
        }

        try
        {
            if (!IsHandleCreated)
            {
                Trail.Mark("枠: 作る");
                CreateHandle();
                SetLayeredWindowAttributes(Handle, 0, 255, LwaAlpha);
                Trail.Mark("枠: 持ち主");
                SetOwner(Handle, Target);
                Trail.Mark("枠: 持ち主 済");
            }

            if (!IsWindowVisible(Target) || IsIconic(Target) || BoundsOf(Target) is not { } bounds || bounds.Width < 20 || bounds.Height < 20)
            {
                if (_shown)
                {
                    ShowWindow(Handle, SwHide);
                    _shown = false;
                }

                return;
            }

            if (bounds.Size != _bounds.Size)
            {
                // 大きさが変わったときだけ、枠の形を作り直す
                _bounds = bounds;
                Trail.Mark("枠: 大きさ");
                var t = Math.Max(1, Thickness * DpiOf(Target) / 96);
                SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SwpNoZOrder | SwpNoActivate);
                var ring = new Region(new Rectangle(0, 0, bounds.Width, bounds.Height));
                ring.Exclude(new Rectangle(t, t, Math.Max(0, bounds.Width - 2 * t), Math.Max(0, bounds.Height - 2 * t)));
                var old = Region;
                Region = ring;
                old?.Dispose();
                Trail.Mark("枠: 大きさ 済");
            }
            else if (bounds.Location != _bounds.Location)
            {
                // 動いただけなら、場所だけ変える
                _bounds = bounds;
                SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, 0, 0, SwpNoZOrder | SwpNoActivate | SwpNoSize);
            }

            if (!_shown)
            {
                Trail.Mark("枠: 出す");
                ShowWindow(Handle, SwShowNoActivate);
                Trail.Mark("枠: 出す 2");
                SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SwpNoZOrder | SwpNoActivate | SwpShowWindow);
                _shown = true;
                Trail.Mark("枠: 出す 済");
            }

            KeepAboveTarget();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ObjectDisposedException or Win32Exception or InvalidOperationException)
        {
            // 枠が出ないだけ (アプリの窓はそのまま使える)
        }
    }

    /// <summary>
    /// 枠がアプリの窓の後ろに回っていたら、すぐ前に戻す。
    /// 「持たれた」窓はふつう持ち主より前に出るが、リモートのアプリの窓は RDP コントロールが重なりを決めていて、
    /// 出たばかりのときなどに枠の前へ出てしまうことがある (枠は動いているのに見えない)。
    /// </summary>
    private void KeepAboveTarget()
    {
        var above = GetWindow(Target, GwHwndPrev);
        for (var hwnd = above; hwnd != IntPtr.Zero; hwnd = GetWindow(hwnd, GwHwndPrev))
        {
            if (hwnd == Handle)
            {
                return;
            }
        }

        // アプリの窓のすぐ上の窓の下 (なければいちばん上) に入れる。ほかのアプリの窓より前には出さない
        Trail.Mark("枠: 前へ");
        SetWindowPos(Handle, above, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
        Trail.Mark("枠: 前へ 済");
    }

    protected override void WndProc(ref Message m)
    {
        const int WmMouseActivate = 0x0021;
        const int MaNoActivate = 3;
        const int WmDpiChanged = 0x02E0;
        if (m.Msg == WmMouseActivate)
        {
            m.Result = MaNoActivate;
            return;
        }

        // DPI の違う画面へ動いたとき、WinForms に大きさを変えさせない (大きさはアプリの窓に合わせる)
        if (m.Msg == WmDpiChanged)
        {
            _bounds = Rectangle.Empty;
            return;
        }

        base.WndProc(ref m);
    }

    /// <summary>見えている窓の四角 (Windows 11 の見えない縁を除く)。取れないときは null。</summary>
    private static Rectangle? BoundsOf(IntPtr hwnd)
    {
        try
        {
            if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var dwm, Marshal.SizeOf<Rect>()) == 0 && dwm.Right > dwm.Left)
            {
                return Rectangle.FromLTRB(dwm.Left, dwm.Top, dwm.Right, dwm.Bottom);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // GetWindowRect に任せる
        }

        return GetWindowRect(hwnd, out var r) && r.Right > r.Left ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;
    }

    private static int DpiOf(IntPtr hwnd)
    {
        try
        {
            var dpi = (int)GetDpiForWindow(hwnd);
            return dpi > 0 ? dpi : 96;
        }
        catch (EntryPointNotFoundException)
        {
            return 96;
        }
    }

    private static void SetOwner(IntPtr hwnd, IntPtr owner)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64(hwnd, GwlpHwndParent, owner);
        }
        else
        {
            SetWindowLong32(hwnd, GwlpHwndParent, owner.ToInt32());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hwnd, int index, int value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
}
