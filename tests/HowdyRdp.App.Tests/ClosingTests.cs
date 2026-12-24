using System.Diagnostics;
using System.Runtime.InteropServices;
using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Tests;
using Xunit.Abstractions;

namespace HowdyRdp.App.Tests;

/// <summary>本物の RDP 接続を使う、値をいくつか変えて動かすテスト (<see cref="RdpFactAttribute"/> と同じ条件)。</summary>
public sealed class RdpTheoryAttribute : TheoryAttribute
{
    public RdpTheoryAttribute()
    {
        if (!Target.Ready && !UiFactAttribute.OnActions)
        {
            Skip = "接続先が用意されていません (GitHub Actions でだけ動かします)。";
        }
    }
}

/// <summary>
/// 接続を閉じても、howdy-rdp が固まらないこと。閉じ方ごとに、つないで閉じる。
/// </summary>
/// <remarks>
/// たまにしか起きない不具合を直したときは、確かめる回数を、直す前に失敗した割合 p から先に決める。
/// 0 回の失敗で「直った」と 95 % 言える回数は n = ln(0.05) ÷ ln(1 − p)。1 % なら 299 回、4 % なら 74 回、毎回なら数回。
/// 直し方を変えない限り、それ以上は繰り返さない。固まるのを直したとき (2026-12) は、デスクトップが 447 回に 6 回 (1.3 %) だったので、
/// 要るのは 222 回。ふだんは、どのテストも変更 1 つにつき 1 回でよい
/// (閉じてすぐ破棄していないことも見るので、直す前の形に戻すと、その 1 回で失敗する)。
/// 数えるときだけ、環境変数 HOWDY_RDP_TEST_CLOSES で増やす。
/// </remarks>
public class ClosingTests(ITestOutputHelper output)
{
    /// <summary>1 つのテストで、つないで閉じる回数。</summary>
    private static readonly int Times = int.TryParse(Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_CLOSES"), out var n) ? n : 1;

    /// <summary>閉じるまで待つ長さ (ログオンしてからのミリ秒)。回ごとに順に使う。</summary>
    private static readonly int[] Waits = [1000, 0, 300, 2500];

    /// <summary>デスクトップの接続。Ask は確認の画面に答えて、Now は確認なしで閉じる。</summary>
    [RdpTheory]
    [InlineData("WindowAsk")]
    [InlineData("WindowNow")]
    [InlineData("TabAsk")]
    [InlineData("TabNow")]
    public void ClosingADesktop_NeverFreezes(string way) => Repeat(way);

    /// <summary>ログオンの前に閉じる。Connecting は接続先に届く前 (証明書の警告が出ているときも)、LoggingIn は届いたあと。</summary>
    [RdpTheory]
    [InlineData("Connecting")]
    [InlineData("LoggingIn")]
    public void ClosingBeforeSignIn_NeverFreezes(string way) => Repeat(way);

    /// <summary>アプリだけ接続。直す前は、AppsNow で毎回固まった。</summary>
    [RdpTheory]
    [InlineData("AppsAsk")]
    [InlineData("AppsNow")]
    public void ClosingAnAppOnlyConnection_NeverFreezes(string way) => Repeat(way);

    private void Repeat(string way)
    {
        var appOnly = way.StartsWith("Apps", StringComparison.Ordinal);
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        using var watch = new FreezeWatch();
        Howdy.Run(dir, async app =>
        {
            watch.Start();
            var controls = new List<AxHost>();
            for (var i = 0; i < Times; i++)
            {
                // 毎回、接続先でサインインからやり直す (サインインの直後がいちばん固まりやすい)
                await Task.Run(() => RemoteSide.SignOut(host.UserName));
                var form = Howdy.SessionForms.Count > 0 ? Howdy.SessionForms[0] : await app.OpenEmptyAsync();
                RdpSessionControl session;
                if (appOnly)
                {
                    session = await AppOnlyConnectionTests.OpenAppAsync(app, host);
                }
                else
                {
                    await new TreeDriver(form).DoubleClickAsync(host);
                    await Howdy.Until(() => app.SessionOf(host) is { IsActive: true }, "接続を始めた状態");
                    session = app.SessionOf(host)!;
                    if (way == "LoggingIn")
                    {
                        await app.ReachedAsync(session);
                    }
                    else if (way != "Connecting")
                    {
                        session = await app.ConnectedAsync(host);
                    }
                }

                var wait = way == "LoggingIn" ? 100 * (i % 4) : Waits[i % Waits.Length];
                await Task.Delay(wait);
                if (way == "Connecting" && i == 0)
                {
                    // 証明書の警告が出ているときに閉じるのも、必ず 1 回は試す
                    await Howdy.Until(() => Desktop.Dialogs().Count > 0, "証明書の警告が出た状態", 20);
                }

                TestLog.Write($"{way} {i + 1} 回目 (待ち {wait} ms、ログオン {(session.IsConnected ? "済み" : "前")})");
                var control = session.All<AxHost>().Single();
                controls.Add(control);
                await CloseAsync(app, form, session, way);
                await Howdy.Until(() => app.SessionOf(host, appOnly) is null, "タブが閉じた状態");

                // 接続先に届いたものは、切断の片付けの途中で破棄しない (すると固まることがある)
                Assert.True(way == "Connecting" || !control.IsDisposed, "閉じてすぐに RDP コントロールを破棄しています。");

                // 頼んだ切断が、裏でちゃんと終わる。確認の画面も残らない
                await Howdy.Until(() => RdpTeardown.Current.Disconnecting == 0, "切断が終わった状態", 15);

                // アプリの窓は RDP コントロールが自分のスレッドで消す。切断の知らせより後になることもある (294 回測って、いちばん遅くて知らせの 0.3 秒後)。
                // 消えずに残るなら、知らせの 10 秒後に破棄するまで残るので、それよりずっと短く待つ
                var leaving = Stopwatch.StartNew();
                await Task.Delay(300);
                await Howdy.Until(() => Desktop.Dialogs().Count == 0 && RemoteAppWindows.Find().Count == 0, "確認の画面もアプリの窓も残っていない状態", 3);
                if (leaving.ElapsedMilliseconds > 500)
                {
                    TestLog.Write($"[閉じる] {way}: 窓が消えるのに、切断の知らせから {leaving.ElapsedMilliseconds} ms かかった");
                }

                TestLog.Write($"{way} {i + 1} 回目 終わり");
            }

            // 預かったものは、しばらくすると全部破棄される (残さない)
            await Howdy.Until(() => RdpTeardown.Current.Held == 0, "閉じた接続が片付いた状態", 30);
            Assert.All(controls, c => Assert.True(c.IsDisposed));
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password }, timeoutSeconds: 60 + (Times * 40), name: way);
        watch.Dispose();
        output.WriteLine($"{way}: {Times} 回、画面が止まった時間の最長 {watch.Longest.TotalMilliseconds:0} ms");
        TestLog.Write($"[閉じる] {way}: {Times} 回、画面が止まった時間の最長 {watch.Longest.TotalMilliseconds:0} ms");
        Assert.True(watch.Longest < TimeSpan.FromSeconds(5), $"画面が {watch.Longest.TotalSeconds:0.0} 秒止まりました。");
        RemoteSide.SignOut(host.UserName);
    }

    /// <summary>
    /// howdy-rdp を終了すると、固まらずにプロセスが終わる。QuitDesktop と QuitApps は接続したまま、QuitAfterClosing はタブを閉じて片付けを待っている間、
    /// WindowsShutdown は接続したまま Windows の終了の知らせを受けたとき (確認の画面を出して Windows の終了を止めないことも見る)。
    /// </summary>
    [RdpTheory]
    [InlineData(QuitProgram.DesktopOpen)]
    [InlineData(QuitProgram.AppsOpen)]
    [InlineData(QuitProgram.AfterClosing)]
    [InlineData(QuitProgram.WindowsShutdown)]
    public void Quitting_EndsTheProcess(string way)
    {
        var host = Target.Host(1);
        using var dir = new TempDir();
        var tookFile = Path.Combine(dir.Path, "took.txt");
        for (var i = 0; i < Times; i++)
        {
            RemoteSide.SignOut(host.UserName);
            File.Delete(tookFile);
            using var process = Process.Start(new ProcessStartInfo(QuitProgram.Exe, [way, tookFile]) { UseShellExecute = false })!;
            var ended = process.WaitForExit(90000);
            if (!ended)
            {
                process.Kill();
            }

            Assert.True(ended, $"{i + 1} 回目: 終了を選んでも、howdy-rdp のプロセスが終わりませんでした。");
            Assert.Equal(0, process.ExitCode);

            // 切断の知らせを待ちきれずに終えたのではない (待つのは 5 秒まで)
            var took = int.Parse(File.ReadAllText(tookFile), System.Globalization.CultureInfo.InvariantCulture);
            TestLog.Write($"[終了] {way} {i + 1} 回目: {took} ms");
            Assert.True(took < 4500, $"{i + 1} 回目: 終了に {took} ms かかりました。");

            // 接続先では、サインアウトではなく切断になっている
            Assert.True(SpinWait.SpinUntil(() => RemoteSide.Find(host.UserName) is { Disconnected: true }, 20000), $"接続先が切断になっていません: {string.Join("、", RemoteSide.All())}");
        }

        RemoteSide.SignOut(host.UserName);
    }

    private static async Task CloseAsync(Howdy app, SessionForm form, RdpSessionControl session, string way)
    {
        if (way == "LoggingIn" && !session.IsConnected)
        {
            form.Close(); // ログオンの前なので、確かめる画面は出ない
            return;
        }

        switch (way)
        {
            case "WindowAsk":
            case "LoggingIn":
                form.BeginInvoke(form.Close);
                await Howdy.Answer(ok: true);
                break;
            case "WindowNow":
            case "AppsNow":
                form.CloseAll();
                break;
            case "TabAsk":
                form.BeginInvoke(() => form.CloseSession(session));
                await Howdy.Answer(ok: true);
                break;
            case "TabNow":
                app.Windows.Close(session, ask: false);
                break;
            case "Connecting":
                form.Close();
                break;
            case "AppsAsk":
                await Desktop.FrontAsync(form);
                await Desktop.ClickAsync(session.All<Button>().Single(b => b.Text == "切断"));
                await Howdy.Answer(ok: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(way), way, null);
        }
    }
}

/// <summary>画面のスレッドが止まっていた時間を、別のスレッドから測る。</summary>
internal sealed class FreezeWatch : IDisposable
{
    private readonly System.Windows.Forms.Timer _beat = new() { Interval = 50 };
    private readonly CancellationTokenSource _stop = new();
    private long _last;
    private long _longest;

    public TimeSpan Longest => TimeSpan.FromMilliseconds(Interlocked.Read(ref _longest));

    /// <summary>画面のスレッドで呼ぶ。</summary>
    public void Start()
    {
        _last = Environment.TickCount64;
        TestLog.Write($"[調査] 画面のスレッド {GetCurrentThreadId():x}");
        _beat.Tick += (_, _) => Interlocked.Exchange(ref _last, Environment.TickCount64);
        _beat.Start();
        new Thread(Watch) { IsBackground = true }.Start();
    }

    public void Dispose() => _stop.Cancel();

    private static void Dump()
    {
        var cdb = new[] { "x64", "arm64", "x86" }.Select(a => $@"C:\Program Files (x86)\Windows Kits\10\Debuggers\{a}\cdb.exe").Where(File.Exists).ToList();
        if (cdb.Count == 0) { TestLog.Write("[調査] cdb がない"); return; }
        // cdb はこのプロセスを止めて見るので、出力をここで受け取ると互いに待ってしまう。ファイルに書かせる
        var log = Path.Combine(Path.GetTempPath(), "cdb-hang.txt");
        var script = Path.Combine(Path.GetTempPath(), "cdb-hang.cmds");
        File.WriteAllLines(script, RuntimeInformation.OSArchitecture == Architecture.Arm64 ? ["~*kc 60", ".echo ===AMD64===", ".effmach amd64", "~*kc 60", "q"] : ["~*kc 60", "q"]);
        using var run = Process.Start(new ProcessStartInfo(cdb[0], ["-pv", "-p", $"{Environment.ProcessId}", "-logo", log, "-y", @"srv*C:\symbols*https://msdl.microsoft.com/download/symbols", "-c", $"$$<{script}"]) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })!;
        var ok = run.WaitForExit(TimeSpan.FromMinutes(6));
        TestLog.Write($"[調査] cdb {(ok ? "終わり" : "終わらない")}");
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    private void Watch()
    {
        var stalled = 0L;
        while (!_stop.IsCancellationRequested)
        {
            var stall = Environment.TickCount64 - Interlocked.Read(ref _last);

            // いつ止まったかが分かるように、1 秒を超えて止まって、また動いたら書いておく
            if (stall < stalled && stalled > 1000)
            {
                TestLog.Write($"[画面] ここまで {stalled / 1000.0:0.0} 秒止まっていた");
            }

            if (stall > 25000 && Environment.GetEnvironmentVariable("PROBE_DUMP") == "1")
            {
                TestLog.Write($"[調査] 固まった ({stall / 1000} 秒)。出ている窓: {string.Join("、", Desktop.Windows().Select(w => $"{w:x} {Desktop.ClassOf(w)}"))}");
                TestLog.Write($"[調査] ここまで: {Trail.Last()}");
                foreach (var w in Desktop.Windows())
                {
                    TestLog.Write($"[調査] 窓 {w:x} {Desktop.ClassOf(w)} スレッド {GetWindowThreadProcessId(w, IntPtr.Zero):x} 持ち主 {GetWindow(w, 4):x}");
                }

                Dump();
                Environment.Exit(3);
            }

            stalled = stall;
            if (stall > Interlocked.Read(ref _longest))
            {
                Interlocked.Exchange(ref _longest, stall);
            }

            Thread.Sleep(20);
        }
    }
}
