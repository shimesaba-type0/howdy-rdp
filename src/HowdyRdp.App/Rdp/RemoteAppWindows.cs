using System.Runtime.InteropServices;
using System.Text;

namespace HowdyRdp.App.Rdp;

/// <summary>
/// アプリだけ接続で出た、リモートのアプリの窓を探す。
/// リモートのアプリの窓は、RDP コントロールがこのプロセスの中に作る (窓のクラス名は RAIL_WINDOW で始まる)。
/// どの接続の窓かは Windows からは分からないので、数えるのと色を付けるのは、アプリだけ接続が 1 本だけのときにする。
/// </summary>
internal static class RemoteAppWindows
{
    private const string ClassPrefix = "RAIL_WINDOW";

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    /// <summary>このプロセスの、見えているリモートのアプリの窓。</summary>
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
                    if (GetClassName(hwnd, name, name.Capacity) > 0 && name.ToString().StartsWith(ClassPrefix, StringComparison.Ordinal))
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
}
