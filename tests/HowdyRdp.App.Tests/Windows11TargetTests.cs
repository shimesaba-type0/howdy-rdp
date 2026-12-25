using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;
using HowdyRdp.Core.Tests;
using Microsoft.Win32;

namespace HowdyRdp.App.Tests;

/// <summary>接続先が Windows 11 のときのテスト。GitHub Actions の windows-11-arm でだけ動かす。</summary>
public sealed class Windows11FactAttribute : FactAttribute
{
    public Windows11FactAttribute()
    {
        if (!UiFactAttribute.OnActions)
        {
            Skip = "Windows 11 のランナーでだけ動かします。";
        }
    }
}

/// <summary>
/// 接続先が Windows 11 でも、Windows Server と同じように動くか。
/// Windows 11 は同時に 1 人しか使えないので、先に画面のほうのユーザーを切断しておく (サインアウトではないので、テストは動き続ける)。
/// そのため、マウスと画面の色は使えない。窓があるか・どこにあるか・接続先で何が動いているかで確かめる。
/// </summary>
public class Windows11TargetTests
{
    // GitHub の Windows 11 は ARM 版だけで、x64 の howdy-rdp と RDP コントロールは命令を変換しながら動く。
    // そのため、つないだ直後の切断で画面が 1〜2 秒、まれに 7 秒ほど止まってから動き出す (12 回続けて試すと、最長 2.2 秒)。
    // ここで見つけたいのは「止まったまま戻らない」ことなので、その分だけ待つ。速さは、x64 の Windows で動かす
    // ClosingTests (5 秒まで) と AppOnlyConnectionTests (100 ms まで) で見る。
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LongestFrameLag = TimeSpan.FromMilliseconds(150); // 200 ms おきの見回りだけで合わせていたら、超える

    private static Dictionary<Guid, string> Passwords(HostEntry host) => new() { [host.Id] = Target.Password };

    [Windows11Fact]
    public void Desktop_OpensAtTheWindowSize_AndClosesWithoutFreezing()
    {
        var host = Target.Host(1);
        host.Rdp = new RdpOptions { DesktopWidth = 1280, DesktopHeight = 720 };
        AssertWindows11();
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        using var watch = new FreezeWatch();
        Howdy.Run(dir, async app =>
        {
            watch.Start();
            var session = await ConnectAsync(app, host, null, appOnly: false);
            await Howdy.Until(() => RemoteSide.Find(host.UserName)?.Display == session.ClientSize, () => $"接続先の画面が {session.ClientSize} の状態 (今は {RemoteSide.Find(host.UserName)?.Display})", 30);
            var closing = System.Diagnostics.Stopwatch.StartNew();
            app.Windows.Close(session, ask: false);
            TestLog.Write($"[Windows 11] 閉じるのに {closing.ElapsedMilliseconds} ms");
            await Howdy.Until(() =>
            {
                var asking = System.Diagnostics.Stopwatch.StartNew();
                var gone = RemoteSide.Find(host.UserName) is { Disconnected: true };
                if (asking.ElapsedMilliseconds > 500)
                {
                    TestLog.Write($"[Windows 11] 接続先の様子を聞くのに {asking.ElapsedMilliseconds} ms");
                }

                return gone;
            }, "接続先で切断された状態", 20);
            TestLog.Write("[Windows 11] 接続先で切断された");
        }, hosts => hosts.Upsert(host), Passwords(host));
        watch.Dispose();
        Assert.True(watch.Longest < LongestPause, $"画面が {watch.Longest.TotalSeconds:0.0} 秒止まりました。");
        RemoteSide.SignOut(host.UserName);
    }

    /// <summary>Windows 11 には管理用セッションの区別がない。付けても、(管理者でないユーザーでも) ふつうにつながる。</summary>
    [Windows11Fact]
    public void AdminSession_ConnectsAsUsual()
    {
        var host = Target.Host(1);
        AssertWindows11();
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.Windows.Tree!.ConnectAdmin(app.Hosts.Find(host.Id)!);
            var session = await app.ConnectedAsync(host);
            Assert.True(session.IsAdmin);
            Assert.True(RemoteSide.Find(host.UserName) is { Active: true });
            app.Windows.Close(session, ask: false);
        }, hosts => hosts.Upsert(host), Passwords(host));
        RemoteSide.SignOut(host.UserName);
    }

    [Windows11Fact]
    public void AppOnly_FrameFollows_AndTheSameWindowComesBackAfterDisconnect()
    {
        var host = Target.Host(1, color: "#C0392B");
        AssertWindows11();
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        using var watch = new FreezeWatch();
        Howdy.Run(dir, async app =>
        {
            watch.Start();
            var session = await ConnectAsync(app, host, host.Apps[0], appOnly: true);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 1, "アプリの窓が 1 つ出た状態", 90);
            var process = Assert.Single(RemoteSide.ProcessesOf(host.UserName, Target.AppName));
            var window = RemoteAppWindows.Find()[0];
            TestLog.Write($"[Windows 11] アプリの窓 {Desktop.Describe(window)} {Desktop.BoundsOf(window)}");

            // 3: 窓を少しずつ動かすと、枠が遅れずに付いてくる
            var frames = app.Windows.Get<Dictionary<IntPtr, AppWindowFrame>>("_appFrames");
            await Howdy.Until(() => frames.ContainsKey(window), "色の枠が付いた状態");
            await Task.Delay(1000);
            var frame = frames[window].Handle;
            Assert.Equal(Desktop.BoundsOf(window), Desktop.RawBoundsOf(frame));
            var start = Desktop.RawBoundsOf(window).Location;
            using var stop = new CancellationTokenSource();
            var measuring = Task.Run(() => AppOnlyConnectionTests.Measure(window, frame, stop.Token));

            // 使う人が引くときと同じように、howdy-rdp の画面のスレッドではないところから動かす。
            // 枠を動かすのは画面のスレッドなので、そこから窓を動かすと、テストが枠のじゃまをする (それで 1 回だけ 318 ms 遅れたことがある)
            await Task.Run(async () =>
            {
                for (var i = 1; i <= 60; i++)
                {
                    Desktop.Move(window, new Point(start.X + (i * 4), start.Y + (i * 2)));
                    await Task.Delay(15);
                }
            });
            await Task.Delay(500);
            stop.Cancel();
            var (samples, moves, longest) = await measuring;
            TestLog.Write($"[Windows 11] 枠の遅れ: 測定 {samples} 回 / 窓の移動 {moves} 回 / 最長 {longest.TotalMilliseconds:0} ms");
            Assert.True(moves >= 10, $"窓が動いた回数が少なすぎて、測れていません ({moves} 回)。");
            Assert.Equal(Desktop.BoundsOf(window), Desktop.RawBoundsOf(frame));
            Assert.True(longest < LongestFrameLag, $"枠が最長 {longest.TotalMilliseconds:0} ms 遅れました。");

            // 1: 切断してもアプリは接続先に残り、アプリを選ばずにつなぐと同じ窓が戻る
            app.Windows.Close(session, ask: false);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 0, "手元のアプリの窓が消えた状態", 20);
            await Howdy.Until(() => RemoteSide.Find(host.UserName) is { Disconnected: true }, "接続先で切断された状態", 20);
            Assert.Equal([process], RemoteSide.ProcessesOf(host.UserName, Target.AppName));
            session = await ConnectAsync(app, host, null, appOnly: true);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 1, "アプリの窓が戻った状態", 60);
            Assert.Equal([process], RemoteSide.ProcessesOf(host.UserName, Target.AppName));
            app.Windows.Close(session, ask: false);
        }, hosts => hosts.Upsert(host), Passwords(host), timeoutSeconds: 360);
        watch.Dispose();
        Assert.True(watch.Longest < LongestPause, $"画面が {watch.Longest.TotalSeconds:0.0} 秒止まりました。");
        RemoteSide.SignOut(host.UserName);
    }

    /// <summary>接続先 (この PC 自身) が、Windows Server ではなく Windows 11 か。ビルド番号だけでは、Windows Server 2025 と区別できない。</summary>
    private static void AssertWindows11()
    {
        Assert.True(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000));
        Assert.Equal("Client", Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "InstallationType", null));
    }

    private static async Task<RdpSessionControl> ConnectAsync(Howdy app, HostEntry host, RemoteAppEntry? program, bool appOnly)
    {
        await app.Windows.Tree!.Connect(app.Hosts.Find(host.Id)!, program, appOnly);
        return await app.ConnectedAsync(host, appOnly);
    }
}
