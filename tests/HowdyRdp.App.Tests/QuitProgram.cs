using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>
/// howdy-rdp を終了するところまでを、1 つのプロセスとして動かす
/// (<see cref="ClosingTests.Quitting_EndsTheProcess"/> が、プロセスがちゃんと終わるかを外から見る)。
/// 引数は、終わり方と、終わるまでの長さ (ミリ秒) を書くファイル。
/// </summary>
internal static class QuitProgram
{
    public const string Desktop = "QuitDesktop";
    public const string Apps = "QuitApps";
    public const string AfterClosing = "QuitAfterClosing";
    public const string WindowsShutdown = "WindowsShutdown";

    public static string Exe => Path.ChangeExtension(typeof(QuitProgram).Assembly.Location, ".exe");

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2 || !Target.Ready)
        {
            return 1;
        }

        var (way, tookFile) = (args[0], args[1]);
        var host = Target.Host(1);
        var took = new Stopwatch();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            File.WriteAllText(tookFile, took.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        using var dir = new TempDir();
        Howdy.RunUntilQuit(dir, async app =>
        {
            RdpSessionControl session;
            if (way == Apps)
            {
                session = await AppOnlyConnectionTests.OpenAppAsync(app, host);
            }
            else
            {
                await new TreeDriver(await app.OpenEmptyAsync()).DoubleClickAsync(host);
                session = await app.ConnectedAsync(host);
            }

            TestLog.Write($"{way}: 終了する");
            switch (way)
            {
                case Desktop or Apps:
                    app.Main.BeginInvoke(app.Main.Close);
                    await Howdy.Answer(ok: true, check: text =>
                    {
                        Assert.Contains("すべて切断して終了しますか?", text);
                        took.Start();
                    });
                    break;
                case AfterClosing:
                    app.Windows.Close(session, ask: false);
                    await Howdy.Until(() => RdpTeardown.Current is { Disconnecting: 0, Held: 1 }, "切断が終わり、片付けを待っている状態");
                    took.Start();
                    app.Main.Close();
                    break;
                case WindowsShutdown:
                    took.Start();
                    _ = Task.Run(EndSession);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(args), way, null);
            }
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password });
        return 0;
    }

    /// <summary>Windows の終了と同じ順に知らせる: まず全部の窓に終わってよいかを聞き、そのあと終わると伝える。</summary>
    private static void EndSession()
    {
        const int wmQueryEndSession = 0x0011;
        const int wmEndSession = 0x0016;
        var windows = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var process);
            if (process == Environment.ProcessId)
            {
                windows.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        TestLog.Write($"Windows の終了を {windows.Count} 個の窓に知らせる");
        foreach (var hwnd in windows)
        {
            if (IsWindow(hwnd) && SendMessage(hwnd, wmQueryEndSession, IntPtr.Zero, IntPtr.Zero) == IntPtr.Zero)
            {
                TestLog.Write($"終わってよいかに、いいえと答えた窓: {global::HowdyRdp.App.Tests.Desktop.Describe(hwnd)}");
                Environment.Exit(3);
            }
        }

        foreach (var hwnd in windows)
        {
            SendMessage(hwnd, wmEndSession, 1, IntPtr.Zero);
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr data);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int process);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
