using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace HowdyRdp.App.Tests;

/// <summary>本物のマウス・窓・画面を触る小さな道具 (user32)。</summary>
internal static class Desktop
{
    private static readonly TimeSpan BetweenClicks = TimeSpan.FromMilliseconds(700);
    private static DateTime _lastClick = DateTime.MinValue;

    /// <summary>
    /// その部品の中の点を、本物のマウスで押す。押す前に窓を前に出し、その点にその部品が見えていることを確かめる
    /// (ほかの窓に隠れていたら、押したことにせず失敗にする)。
    /// </summary>
    public static async Task ClickAsync(Control control, Point at, bool twice = false, MouseButtons button = MouseButtons.Left)
    {
        await FrontAsync(control);

        // 入りきらずにスクロールする画面なら、使う人と同じように、見えるところまでスクロールしてから
        for (var parent = control.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ScrollableControl { AutoScroll: true } scroll)
            {
                scroll.ScrollControlIntoView(control);
            }
        }

        // 前のクリックとつながって、ダブルクリックと見なされないように
        var wait = _lastClick + BetweenClicks - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait);
        }

        var screen = control.PointToScreen(at);
        SetCursor(screen);
        await Task.Delay(60);

        // 知らせの行が増えたりして部品が動いたところなら、落ち着くまで追いかける
        for (var i = 0; i < 20 && control.PointToScreen(at) != screen; i++)
        {
            screen = control.PointToScreen(at);
            SetCursor(screen);
            await Task.Delay(150);
        }

        var hit = WindowFromPoint(screen);
        if (hit != control.Handle)
        {
            throw new InvalidOperationException($"{screen} にあるのは {control.GetType().Name} ではなく {Describe(hit)} でした。");
        }

        var (down, up) = button switch
        {
            MouseButtons.Right => (MouseRightDown, MouseRightUp),
            MouseButtons.Middle => (MouseMiddleDown, MouseMiddleUp),
            _ => (MouseLeftDown, MouseLeftUp),
        };
        for (var i = 0; i < (twice ? 2 : 1); i++)
        {
            Send(down);
            Send(up);
        }

        _lastClick = DateTime.UtcNow;
        await Task.Delay(120);
    }

    public static Task ClickAsync(Control control) => ClickAsync(control, new Point(control.Width / 2, control.Height / 2));

    /// <summary>ツールバーやメニューの項目を押す。</summary>
    public static Task ClickAsync(ToolStripItem item)
    {
        var strip = item.Owner ?? throw new InvalidOperationException($"「{item.Text}」が画面に出ていません。");
        return ClickAsync(strip, new Point(item.Bounds.Left + (item.Bounds.Width / 2), item.Bounds.Top + (item.Bounds.Height / 2)));
    }

    /// <summary>画面のその点を押す (リモートの画面のように、中が別のところで動いている部品に使う)。</summary>
    public static async Task ClickScreenAsync(Point screen)
    {
        SetCursor(screen);
        await Task.Delay(100);
        Send(MouseLeftDown);
        Send(MouseLeftUp);
        _lastClick = DateTime.UtcNow;
        await Task.Delay(300);
    }

    /// <summary>画面の点から点へ、左ボタンを押したまま動かす。</summary>
    public static async Task DragAsync(Point from, Point to, int steps = 30, int stepMs = 15)
    {
        SetCursor(from);
        await Task.Delay(200);
        Send(MouseLeftDown);
        await Task.Delay(150);
        for (var i = 1; i <= steps; i++)
        {
            SetCursor(new Point(from.X + ((to.X - from.X) * i / steps), from.Y + ((to.Y - from.Y) * i / steps)));
            Send(MouseMove);
            await Task.Delay(stepMs);
        }

        await Task.Delay(150);
        Send(MouseLeftUp);
        _lastClick = DateTime.UtcNow;
        await Task.Delay(200);
    }

    /// <summary>その部品の窓を前に出す。</summary>
    public static async Task FrontAsync(Control control)
    {
        var top = GetAncestor(control.Handle, GaRoot);
        if (GetForegroundWindow() == top || control is ToolStripDropDown || control.FindForm() is { ShowInTaskbar: false, FormBorderStyle: FormBorderStyle.None })
        {
            return;
        }

        // 前にいるアプリでないと前に出せない決まりがあるので、キーを 1 回打って「最後に操作したアプリ」になる
        keybd_event(0x12, 0, 0, IntPtr.Zero);
        keybd_event(0x12, 0, 2, IntPtr.Zero);
        SetForegroundWindow(top);
        await Task.Delay(150);
    }

    /// <summary>いま前にいる窓 (ほかのアプリのものも)。</summary>
    public static IntPtr Foreground => GetForegroundWindow();

    /// <summary>いまキーの入力先になっている部品の種類 (ほかのアプリのものも)。</summary>
    public static string FocusedClass
    {
        get
        {
            var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
            return GetGUIThreadInfo(0, ref info) && info.Focus != IntPtr.Zero ? ClassOf(info.Focus) : "";
        }
    }

    public static bool IsFront(Form form) => GetForegroundWindow() == form.Handle;

    /// <summary>画面に見えているとおりに、部品のところを写す。</summary>
    public static Bitmap Capture(Control control) => Capture(control.RectangleToScreen(control.ClientRectangle));

    public static Bitmap Capture(Rectangle screen)
    {
        var bitmap = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
        return bitmap;
    }

    /// <summary>画面全体を PNG に残す (HOWDY_RDP_TEST_SHOTS のフォルダー。なければ何もしない)。</summary>
    public static void Shot(string name)
    {
        if (Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_SHOTS") is not { Length: > 0 } dir)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(dir);
            using var bitmap = Capture(SystemInformation.VirtualScreen);
            bitmap.Save(Path.Combine(dir, $"{name}.png"), ImageFormat.Png);
        }
        catch (Exception ex) when (ex is Win32Exception or ExternalException or IOException)
        {
            // 写真が撮れなくても、テストの結果は変えない
        }
    }

    /// <summary>色がちょうど同じ点の数。</summary>
    public static int Count(Bitmap bitmap, Rectangle area, Color color)
    {
        area.Intersect(new Rectangle(Point.Empty, bitmap.Size));
        var n = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.R == color.R && c.G == color.G && c.B == color.B)
                {
                    n++;
                }
            }
        }

        return n;
    }

    /// <summary>このプロセスの、見えている標準のダイアログ (確認の画面など)。</summary>
    public static IReadOnlyList<IntPtr> Dialogs() => Windows().Where(h => ClassOf(h) == "#32770").ToList();

    /// <summary>このプロセスの、見えているいちばん外側の窓。</summary>
    public static IReadOnlyList<IntPtr> Windows()
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)Environment.ProcessId && IsWindowVisible(hwnd))
            {
                found.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>ダイアログの題名と、中の文字をすべて。</summary>
    public static string TextOf(IntPtr dialog)
    {
        var text = new StringBuilder(Title(dialog));
        EnumChildWindows(dialog, (child, _) =>
        {
            var t = Title(child);
            if (t.Length > 0)
            {
                text.Append('\n').Append(t);
            }

            return true;
        }, IntPtr.Zero);
        return text.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>ダイアログの中の、その文字のボタンを押す (「&amp;」の印は無視)。なければ false。</summary>
    public static bool PressButton(IntPtr dialog, params string[] texts)
    {
        var found = IntPtr.Zero;
        EnumChildWindows(dialog, (child, _) =>
        {
            if (ClassOf(child) == "Button" && texts.Contains(Title(child).Replace("&", "", StringComparison.Ordinal)))
            {
                found = child;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found != IntPtr.Zero && PostMessage(found, 0x00F5, 0, IntPtr.Zero); // BM_CLICK
    }

    /// <summary>確認の画面のボタンを押す (OK は 1、キャンセルは 2)。</summary>
    public static void Press(IntPtr dialog, int buttonId) => PostMessage(dialog, 0x0111, buttonId, IntPtr.Zero);

    public static Rectangle BoundsOf(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9, out var r, Marshal.SizeOf<Rect>()) != 0 || r.Right <= r.Left)
        {
            GetWindowRect(hwnd, out r);
        }

        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    public static Rectangle RawBoundsOf(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var r);
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>PC をロックしたときに Windows から届く知らせを、このプロセスに送る (本当にロックすると、テストも動かせなくなるため)。</summary>
    public static void TellPcLocked()
    {
        // .NET の SystemEvents が、知らせを受けるために持っている見えない窓
        var sent = 0;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)Environment.ProcessId && ClassOf(hwnd).StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal))
            {
                PostMessage(hwnd, 0x02B1, 7, IntPtr.Zero); // WM_WTSSESSION_CHANGE、WTS_SESSION_LOCK
                sent++;
            }

            return true;
        }, IntPtr.Zero);
        Assert.True(sent > 0, "知らせを受ける窓が見つかりません。");
    }

    public static string Describe(IntPtr hwnd) => $"{ClassOf(hwnd)}「{Title(hwnd)}」";

    public static string Title(IntPtr hwnd)
    {
        var text = new StringBuilder(4000);
        SendMessageTimeout(hwnd, 0x000D, text.Capacity, text, 2, 1000, out _);
        return text.ToString();
    }

    public static string ClassOf(IntPtr hwnd)
    {
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    public static bool Exists(IntPtr hwnd) => IsWindow(hwnd);

    public static void Close(IntPtr hwnd) => PostMessage(hwnd, 0x0010, 0, IntPtr.Zero);

    /// <summary>窓を前に出す (リモートのアプリの窓用)。</summary>
    public static void Front(IntPtr hwnd)
    {
        keybd_event(0x12, 0, 0, IntPtr.Zero);
        keybd_event(0x12, 0, 2, IntPtr.Zero);
        SetForegroundWindow(hwnd);
    }

    /// <summary>窓を動かす (大きさと前後はそのまま)。</summary>
    public static void Move(IntPtr hwnd, Point to) => SetWindowPos(hwnd, IntPtr.Zero, to.X, to.Y, 0, 0, 0x0001 | 0x0004 | 0x0010);

    /// <summary>「常に手前に表示」にする・やめる。</summary>
    public static void SetTopmost(IntPtr hwnd, bool topmost) => SetWindowPos(hwnd, topmost ? -1 : -2, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

    private static void SetCursor(Point p) => SetCursorPos(p.X, p.Y);

    private static void Send(uint flags) => mouse_event(flags, 0, 0, 0, IntPtr.Zero);

    private const uint MouseMove = 0x0001;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008;
    private const uint MouseRightUp = 0x0010;
    private const uint MouseMiddleDown = 0x0020;
    private const uint MouseMiddleUp = 0x0040;
    private const uint GaRoot = 2;

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public Rect CaretRect;
    }

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, nint wParam, StringBuilder lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, nint wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
}
