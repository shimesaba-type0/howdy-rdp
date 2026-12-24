using System.Diagnostics;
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
/// 接続を閉じても、howdy-rdp が固まらないこと。つないで閉じるのを、閉じ方と待つ長さを変えて何度も繰り返す。
/// </summary>
public class ClosingTests(ITestOutputHelper output)
{
    /// <summary>1 つのテストで、つないで閉じる回数。</summary>
    private static readonly int Times = int.TryParse(Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_CLOSES"), out var n) ? n : 12;

    /// <summary>閉じるまで待つ長さ (ログオンしてからのミリ秒)。回ごとに順に使う。</summary>
    private static readonly int[] Waits = [0, 300, 1000, 2500];

    [RdpTheory]
    [InlineData("window")]
    [InlineData("window-direct")]
    [InlineData("tab")]
    [InlineData("command")]
    [InlineData("connecting")]
    [InlineData("app-only")]
    [InlineData("app-only-direct")]
    public void ClosingAConnection_NeverFreezes(string way)
    {
        var appOnly = way.StartsWith("app-only", StringComparison.Ordinal);
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        using var watch = new FreezeWatch();
        Howdy.Run(dir, async app =>
        {
            watch.Start();
            for (var i = 0; i < Times; i++)
            {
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
                    if (way != "connecting")
                    {
                        session = await app.ConnectedAsync(host);
                    }
                }

                var wait = Waits[i % Waits.Length];
                await Task.Delay(wait);
                watch.Mark($"{way} {i + 1} 回目 (待ち {wait} ms、ログオン {(session.IsConnected ? "済み" : "前")})");
                await CloseAsync(app, form, session, way);
                await Howdy.Until(() => app.SessionOf(host, appOnly) is null, "タブが閉じた状態");
                await Task.Delay(1500);
                watch.Mark($"{way} {i + 1} 回目 終わり");
            }
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password }, timeoutSeconds: 60 + (Times * 25));
        output.WriteLine($"{way}: {Times} 回、画面が止まった時間の最長 {watch.Longest.TotalMilliseconds:0} ms");
        TestLog.Write($"[閉じる] {way}: {Times} 回、画面が止まった時間の最長 {watch.Longest.TotalMilliseconds:0} ms");
        RemoteSide.SignOut(host.UserName);
    }

    private static async Task CloseAsync(Howdy app, SessionForm form, RdpSessionControl session, string way)
    {
        switch (way)
        {
            case "window":
                form.BeginInvoke(form.Close);
                await Howdy.Answer(ok: true);
                break;
            case "window-direct":
            case "app-only-direct":
                form.CloseAll();
                break;
            case "tab":
                form.BeginInvoke(() => form.CloseSession(session));
                await Howdy.Answer(ok: true);
                break;
            case "command":
                app.Windows.Close(session, ask: false);
                break;
            case "connecting":
                form.Close();
                break;
            case "app-only":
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
    private volatile string _mark = "";

    public TimeSpan Longest => TimeSpan.FromMilliseconds(Interlocked.Read(ref _longest));

    public void Mark(string text)
    {
        _mark = text;
        TestLog.Write(text);
    }

    /// <summary>画面のスレッドで呼ぶ。</summary>
    public void Start()
    {
        _last = Environment.TickCount64;
        _beat.Tick += (_, _) => Interlocked.Exchange(ref _last, Environment.TickCount64);
        _beat.Start();
        new Thread(Watch) { IsBackground = true }.Start();
    }

    public void Dispose() => _stop.Cancel();

    private void Watch()
    {
        var dumped = false;
        while (!_stop.IsCancellationRequested)
        {
            var stall = Environment.TickCount64 - Interlocked.Read(ref _last);
            if (stall > Interlocked.Read(ref _longest))
            {
                Interlocked.Exchange(ref _longest, stall);
            }

            if (stall > 12000 && !dumped)
            {
                dumped = true;
                TestLog.Write($"[固まった] {_mark}");
                Dump();
                Environment.Exit(77);
            }

            Thread.Sleep(20);
        }
    }

    private static void Dump()
    {
        var cdb = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_CDB");
        if (string.IsNullOrEmpty(cdb) || !File.Exists(cdb))
        {
            return;
        }

        var file = Path.Combine(Path.GetTempPath(), $"stack-{Environment.ProcessId}.txt");
        using var p = Process.Start(new ProcessStartInfo(cdb, $"-pv -p {Environment.ProcessId} -logo \"{file}\" -c \"~*kc 40;q\"") { UseShellExecute = false, CreateNoWindow = true });
        p?.WaitForExit(180000);
    }
}
