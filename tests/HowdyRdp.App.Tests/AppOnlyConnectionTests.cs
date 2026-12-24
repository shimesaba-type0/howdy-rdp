using System.Diagnostics;
using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Tests;
using Xunit.Abstractions;

namespace HowdyRdp.App.Tests;

/// <summary>アプリだけ接続 (RemoteApp) を、本物の接続で。</summary>
public class AppOnlyConnectionTests(ITestOutputHelper output)
{
    [RdpFact]
    public void Disconnect_ThenConnectWithoutAnApp_BringsTheSameWindowBack()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var session = await OpenAppAsync(app, host);
            var process = Assert.Single(RemoteSide.ProcessesOf(host.UserName, Target.AppName));
            Desktop.Shot("01-アプリの窓");

            // 「切断」を押す。手元の窓は消え、接続先ではアプリが動いたまま残る
            await Desktop.ClickAsync(session.All<Button>().Single(b => b.Text == "切断"));
            var text = await Howdy.Answer(ok: true);
            Assert.Contains("接続先で開いたまま残ります", text);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 0, "手元のアプリの窓が消えた状態", 20);
            await Howdy.Until(() => RemoteSide.Find(host.UserName) is { Disconnected: true }, "接続先で切断された状態", 20);
            Assert.Equal([process], RemoteSide.ProcessesOf(host.UserName, Target.AppName));

            // アプリを選ばずに接続すると、同じアプリの窓が戻る (新しくは開かない)
            await ConnectWithoutAppAsync(app, host);
            await app.ConnectedAsync(host, appOnly: true);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 1, "アプリの窓が戻った状態", 40);
            Desktop.Shot("01-戻った窓");
            Assert.Equal([process], RemoteSide.ProcessesOf(host.UserName, Target.AppName));
        }, hosts => hosts.Upsert(host), Passwords(host));
        RemoteSide.SignOut(host.UserName);
    }

    [RdpFact]
    public void ConnectWithoutAnApp_WhenNothingIsOpen_StaysConnected()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await ConnectWithoutAppAsync(app, host);
            var session = await app.ConnectedAsync(host, appOnly: true);
            var connection = session.ConnectionId;

            // アプリを 1 つも開かないと Windows が 2 分で切ることがあるので、それより長く待つ
            for (var i = 0; i < 150; i++)
            {
                await Task.Delay(1000);
                Assert.True(session.IsConnected, $"{i + 1} 秒で切断されました (理由 {session.LastDisconnectReason}、拡張 {session.LastExtendedReason})。");
            }

            Desktop.Shot("02-アプリなしで接続中");
            Assert.Equal(connection, session.ConnectionId);
            Assert.Empty(RemoteAppWindows.Find());
            Assert.True(RemoteSide.Find(host.UserName) is { Active: true });

            // そのまま、アプリも開ける
            session.OpenApp(host.Apps[0]);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 1, "アプリの窓が出た状態", 40);
        }, hosts => hosts.Upsert(host), Passwords(host), timeoutSeconds: 360);
        RemoteSide.SignOut(host.UserName);
    }

    [RdpFact]
    public void ColorFrame_FollowsTheWindow_WhileItIsDragged()
    {
        var host = Target.Host(1, color: "#C0392B");

        // 引いている途中の窓も描く設定 (LAN)。線だけを動かす設定だと、窓が動くのは最後の 1 回だけになり、測れない
        host.Rdp = new RdpOptions { ConnectionType = RdpConnectionType.Lan };
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await OpenAppAsync(app, host);
            var window = RemoteAppWindows.Find()[0];
            var frames = app.Windows.Get<Dictionary<IntPtr, AppWindowFrame>>("_appFrames");
            await Howdy.Until(() => frames.ContainsKey(window), "色の枠が付いた状態");
            await Task.Delay(1000);
            var frame = frames[window].Handle;
            Assert.Equal(Desktop.BoundsOf(window), Desktop.RawBoundsOf(frame));

            // 窓の位置と枠の位置を、別のスレッドで細かく測りながら、タイトル バーをマウスで引く
            var start = Desktop.BoundsOf(window);
            using var stop = new CancellationTokenSource();
            var measuring = Task.Run(() => Measure(window, frame, stop.Token));
            Desktop.Front(window);
            await Task.Delay(300);
            var grip = new Point(start.Left + (start.Width / 2), start.Top + 12);
            await Desktop.DragAsync(grip, new Point(grip.X + 300, grip.Y + 180), steps: 90, stepMs: 12);
            Desktop.Shot("03-動かしたあとの枠");
            await Task.Delay(500);
            stop.Cancel();
            var (samples, moves, longest) = await measuring;
            var end = Desktop.BoundsOf(window);
            output.WriteLine($"窓: {start} → {end}。測った回数 {samples}、窓が動いた回数 {moves}、枠が遅れていた時間の最長 {longest.TotalMilliseconds:0} ms");
            TestLog.Write($"[枠の遅れ] {start} → {end} / 測定 {samples} 回 / 窓の移動 {moves} 回 / 最長 {longest.TotalMilliseconds:0} ms");

            Assert.True(end.X - start.X > 200, $"窓が動いていません ({start} → {end})。");
            Assert.True(moves >= 10, $"窓が動いた回数が少なすぎて、測れていません ({moves} 回)。");
            Assert.Equal(end, Desktop.RawBoundsOf(frame));

            // 直す前は 200 ms おきに合わせていた。その半分より短ければ、動きの知らせで合わせている
            Assert.True(longest < TimeSpan.FromMilliseconds(100), $"枠が最長 {longest.TotalMilliseconds:0} ms 遅れました。");
            TestLog.Write("閉じる");
        }, hosts => hosts.Upsert(host), Passwords(host), timeoutSeconds: 75);
        RemoteSide.SignOut(host.UserName);
    }

    [RdpFact]
    public void Diag()
    {
        var mode = Environment.GetEnvironmentVariable("HOWDY_CASE") ?? "";
        var host = Target.Host(1, color: mode.Contains("color") ? "#C0392B" : null);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var session = await OpenAppAsync(app, host);
            var window = RemoteAppWindows.Find()[0];
            TestLog.Write($"画面のスレッド {GetCurrentThreadId()}、アプリの窓のスレッド {GetWindowThreadProcessId(window, out _)}");
            if (mode.Contains("front"))
            {
                Desktop.Front(window);
                await Task.Delay(500);
            }

            TestLog.Write("切断を押す");
            await Desktop.ClickAsync(session.All<Button>().Single(b => b.Text == "切断"));
            await Howdy.Answer(ok: true);
            await Howdy.Until(() => RemoteAppWindows.Find().Count == 0, "消えた", 20);
            TestLog.Write("切断できた");
        }, hosts => hosts.Upsert(host), Passwords(host), timeoutSeconds: 70);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [RdpFact]
    public void SignOut_TellsHowToKeepTheApps_AndCancelKeepsThem()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var session = await OpenAppAsync(app, host);

            // 「アプリを開く ▾」のメニューの下にある「サインアウト…」
            var text = await SignOutFromMenuAsync(session, ok: false);
            output.WriteLine(text);
            Assert.Contains($"{host.Title} でサインアウトしますか?", text);
            Assert.Contains("保存していない内容は消えることがあります。", text);
            Assert.Contains("アプリを残したまま終わるときは、ここで「キャンセル」を押してから、「切断」を押してください。", text);

            // キャンセルなら、何も終わらない
            await Task.Delay(3000);
            Assert.True(session.IsConnected);
            Assert.Single(RemoteAppWindows.Find());

            // OK なら、接続先でほんとうにサインアウトする
            await SignOutFromMenuAsync(session, ok: true);
            await Howdy.Until(() => RemoteSide.Find(host.UserName) is null, "接続先のセッションが終わった状態", 60);
            await Howdy.Until(() => !session.IsConnected, "howdy-rdp も切断になった状態", 20);
        }, hosts => hosts.Upsert(host), Passwords(host));
    }

    private static Dictionary<Guid, string> Passwords(HostEntry host) => new() { [host.Id] = Target.Password };

    /// <summary>ツリーの右クリックの「アプリだけ接続」から、アプリを 1 つ開く。</summary>
    private static async Task<RdpSessionControl> OpenAppAsync(Howdy app, HostEntry host)
    {
        await PickFromTreeMenuAsync(app, host, host.Apps[0].Title);
        var session = await app.ConnectedAsync(host, appOnly: true);
        await Howdy.Until(() => RemoteAppWindows.Find().Count == 1, "アプリの窓が 1 つ出た状態", 60);
        TestLog.Write($"アプリの窓: {Desktop.Describe(RemoteAppWindows.Find()[0])} {Desktop.BoundsOf(RemoteAppWindows.Find()[0])}");
        await Task.Delay(1000);
        return session;
    }

    private static Task ConnectWithoutAppAsync(Howdy app, HostEntry host) => PickFromTreeMenuAsync(app, host, "アプリを選ばずに接続");

    private static async Task PickFromTreeMenuAsync(Howdy app, HostEntry host, string item)
    {
        var form = Howdy.SessionForms.Count > 0 ? Howdy.SessionForms[0] : await app.OpenEmptyAsync();
        await new TreeDriver(form).RightClickAsync(host);
        var menu = OpenMenu("アプリだけ接続") ?? throw new InvalidOperationException("右クリックのメニューが出ていません。");
        var apps = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "アプリだけ接続");
        await Desktop.ClickAsync(apps);
        await Howdy.Until(() => apps.DropDown.Visible, "アプリのメニューが出た状態");
        await Desktop.ClickAsync(apps.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == item));
    }

    private static async Task<string> SignOutFromMenuAsync(RdpSessionControl session, bool ok)
    {
        var panel = session.All<AppOnlyPanel>().Single();
        await Desktop.ClickAsync(panel.All<Button>().Single(b => b.Text.StartsWith("アプリを開く", StringComparison.Ordinal)));
        var menu = panel.Get<ContextMenuStrip>("_menu");
        await Howdy.Until(() => menu.Visible, "「アプリを開く」のメニューが出た状態");
        await Desktop.ClickAsync(menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text!.StartsWith("サインアウト", StringComparison.Ordinal)));
        return await Howdy.Answer(ok);
    }

    /// <summary>今出ている右クリックのメニュー。</summary>
    private static ContextMenuStrip? OpenMenu(string withItem) => Desktop.Windows()
        .Select(Control.FromHandle)
        .OfType<ContextMenuStrip>()
        .FirstOrDefault(m => m.Items.Cast<ToolStripItem>().Any(i => i.Text == withItem));

    /// <summary>枠が窓とずれていた時間のうち、いちばん長く続いたもの。</summary>
    private static (int Samples, int Moves, TimeSpan Longest) Measure(IntPtr window, IntPtr frame, CancellationToken stop)
    {
        var samples = 0;
        var moves = 0;
        var longest = TimeSpan.Zero;
        var last = Rectangle.Empty;
        long? since = null;
        while (!stop.IsCancellationRequested)
        {
            var now = Stopwatch.GetTimestamp();
            var target = Desktop.BoundsOf(window);
            var ring = Desktop.RawBoundsOf(frame);
            samples++;
            if (target != last)
            {
                moves += last.IsEmpty ? 0 : 1;
                last = target;
            }

            if (ring == target)
            {
                since = null;
            }
            else
            {
                since ??= now;
                var behind = Stopwatch.GetElapsedTime(since.Value, now);
                longest = behind > longest ? behind : longest;
            }

            Thread.Sleep(1);
        }

        return (samples, moves, longest);
    }
}
