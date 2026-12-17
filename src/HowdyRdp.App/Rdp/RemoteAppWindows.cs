using System.Runtime.InteropServices;
using System.Text;

namespace HowdyRdp.App.Rdp;

/// <summary>
/// アプリだけ接続で出た、リモートのアプリの窓を探す。
/// リモートのアプリの窓は、RDP コントロールがこのプロセスの中に作る (窓のクラス名は RAIL_WINDOW で始まる)。
/// どの接続の窓かは Windows からは分からないので、数えるのと色を付けるのは、アプリだけ接続が 1 本だけのときにする。
/// RAIL_WINDOW には、ツール チップやメニュー、影などの小さな窓も入るので、
/// タイトルがあって、見えているほかの窓に持たれていない、ある程度の大きさの窓 (アプリの本体の窓) だけを数える。
/// </summary>
internal static class RemoteAppWindows
{
    private const string ClassPrefix = "RAIL_WINDOW";
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const uint GwOwner = 4;
    private const int MinSize = 64;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    // GetWindowTextLength は窓へメッセージを送るので、窓に覚えてあるタイトルを読むだけのこちらを使う
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>このプロセスの、見えているリモートのアプリの本体の窓。</summary>
    public static IReadOnlyList<IntPtr> Find()
    {
        var found = new List<IntPtr>();
        var pid = (uint)Environment.ProcessId;
        var name = new StringBuilder(64);
        try
        {
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out var owner);
                if (owner == pid && IsWindowVisible(hwnd))
                {
                    name.Clear();
                    if (GetClassName(hwnd, name, name.Capacity) > 0 && name.ToString().StartsWith(ClassPrefix, StringComparison.Ordinal) && IsMainWindow(hwnd))
                    {
                        found.Add(hwnd);
                    }
                }

                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 探せないときは 0 個として扱う
        }

        return found;
    }

    /// <summary>アプリの本体の窓か (ツール チップ・メニュー・影・持たれた小さな窓を除く)。</summary>
    private static bool IsMainWindow(IntPtr hwnd)
    {
        // 見えている窓に持たれた窓 (保存の画面など) は、本体の窓の一部として数えない
        var owner = GetWindow(hwnd, GwOwner);
        if ((GetWindowLong(hwnd, GwlExStyle) & WsExToolWindow) != 0 || (owner != IntPtr.Zero && IsWindowVisible(owner)) || InternalGetWindowText(hwnd, new StringBuilder(2), 2) == 0)
        {
            return false;
        }

        // 最小化した窓は小さな四角になるので、大きさでは除かない
        return IsIconic(hwnd) || (GetWindowRect(hwnd, out var r) && r.Right - r.Left >= MinSize && r.Bottom - r.Top >= MinSize);
    }
}
