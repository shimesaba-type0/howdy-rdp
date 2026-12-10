using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HowdyRdp.App.Rdp;

/// <summary>
/// RDP コントロールが出す「接続先の確認の警告」(証明書を確かめられない など) を前に出す。
/// 警告はこのプロセスのダイアログとして出るが、ほかの窓の後ろに出ることがある。
/// 後ろに出たまま答えずにいると、接続先が待ちきれずに切断する (理由コード 2308)。
/// しばらくのあいだ警告を探し、見つかったら前に出して、タスクバーでも点滅させる。
/// 警告の中身には触らない (「はい」「いいえ」はユーザーが選ぶ)。
/// </summary>
internal sealed class RdpWarningFocus : IDisposable
{
    /// <summary>WinForms の窓のクラス名の始まり (howdy-rdp 自身の窓は対象にしない)。</summary>
    private const string WinFormsClassPrefix = "WindowsForms10.";

    private readonly CancellationTokenSource _cts = new();
    private readonly IReadOnlySet<IntPtr> _before;

    private RdpWarningFocus(IReadOnlySet<IntPtr> before)
    {
        _before = before;
        _ = Task.Run(() => PollAsync(_cts.Token));
    }

    /// <summary>
    /// 今出ている窓を控える。接続を始める前に呼び、警告が出たら <see cref="Start"/> に渡す
    /// (警告が出たという知らせより先に、警告の窓ができていることがあるため)。
    /// </summary>
    public static IReadOnlySet<IntPtr> Snapshot()
    {
        try
        {
            return FindDialogs().ToHashSet();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return new HashSet<IntPtr>();
        }
    }

    /// <summary>before にない、新しく出た窓を探して前に出す。</summary>
    public static RdpWarningFocus Start(IReadOnlySet<IntPtr> before) => new(before);

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task PollAsync(CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!token.IsCancellationRequested && DateTime.UtcNow < deadline)
        {
            var dialog = FindDialogs().FirstOrDefault(h => !_before.Contains(h));
            if (dialog != IntPtr.Zero)
            {
                BringToFront(dialog);
                return;
            }

            try
            {
                await Task.Delay(100, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// このプロセスの、見えていて題名のある窓のうち、howdy-rdp 自身 (WinForms) の窓でないもの。
    /// RDP コントロールの警告 (題名は「リモート デスクトップ接続」) はこれに当たる。
    /// </summary>
    private static List<IntPtr> FindDialogs()
    {
        var pid = (uint)Environment.ProcessId;
        var found = new List<IntPtr>();
        var className = new char[256];
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd)
                && GetWindowThreadProcessId(hwnd, out var owner) != 0 && owner == pid
                && GetWindowTextLengthW(hwnd) > 0
                && GetClassNameW(hwnd, className, className.Length) is var length and > 0
                && !new string(className, 0, length).StartsWith(WinFormsClassPrefix, StringComparison.Ordinal))
            {
                found.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static void BringToFront(IntPtr hwnd)
    {
        try
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SwRestore);
            }

            if (!SetForegroundWindow(hwnd) || GetForegroundWindow() != hwnd)
            {
                // Windows はほかのアプリが前にいると前に出すのを許さないことがある。
                // 前にいる窓の入力の流れに一時的につないでから、もう一度前に出す。
                var foreground = GetForegroundWindow();
                var foregroundThread = GetWindowThreadProcessId(foreground, out _);
                var thisThread = GetCurrentThreadId();
                var attached = foregroundThread != 0 && foregroundThread != thisThread
                    && AttachThreadInput(thisThread, foregroundThread, true);
                try
                {
                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                }
                finally
                {
                    if (attached)
                    {
                        AttachThreadInput(thisThread, foregroundThread, false);
                    }
                }
            }

            // それでも前に出なかったときのために、タスクバーで点滅させる (前に出たら止まる)
            var flash = new FlashWInfo
            {
                Size = (uint)Marshal.SizeOf<FlashWInfo>(),
                Hwnd = hwnd,
                Flags = FlashwAll | FlashwTimerNoFg,
                Count = 0,
                Timeout = 0,
            };
            FlashWindowEx(ref flash);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            Debug.WriteLine(ex);
        }
    }

    private const int SwRestore = 9;
    private const uint FlashwAll = 3;
    private const uint FlashwTimerNoFg = 12;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashWInfo
    {
        public uint Size;
        public IntPtr Hwnd;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextLengthW(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(IntPtr hwnd, [Out] char[] className, int maxCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool doAttach);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashWInfo info);
}
