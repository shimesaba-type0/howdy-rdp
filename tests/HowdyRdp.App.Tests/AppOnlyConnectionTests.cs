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
            await DisconnectAsync(session);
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
            await DisconnectAsync(session);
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
            var session = await OpenAppAsync(app, host);
            var window = RemoteAppWindows.Find()[0];
            var frames = app.Windows.Get<Dictionary<IntPtr, AppWindowFrame>>("_appFrames");
            await Howdy.Until(() => frames.ContainsKey(window), "色の枠が付いた状態");

            // howdy-rdp の窓に隠れていると色を見られないので、アプリの窓を前に出してから
            Desktop.Front(window);
            await Task.Delay(1000);
            var frame = frames[window].Handle;
            Assert.Equal(Desktop.BoundsOf(window), Desktop.RawBoundsOf(frame));
            await AssertColoredAsync(window);

            // 窓の位置と枠の位置を、別のスレッドで細かく測りながら、タイトル バーをマウスで引く
            var start = Desktop.BoundsOf(window);
            using var stop = new CancellationTokenSource();
            var measuring = Task.Run(() => Measure(window, frame, stop.Token));
            Desktop.Front(window);
            await Task.Delay(300);
            var grip = new Point(start.Left + (start.Width / 2), start.Top + 12);
            await Desktop.DragAsync(grip, new Point(grip.X + 300, grip.Y + 180), steps: 90, stepMs: 12);
            await Task.Delay(500);
            stop.Cancel();
            var (samples, moves, longest) = await measuring;
            Desktop.Shot("03-動かしたあとの枠");
            var end = Desktop.BoundsOf(window);
            output.WriteLine($"窓: {start} → {end}。測った回数 {samples}、窓が動いた回数 {moves}、枠が遅れていた時間の最長 {longest.TotalMilliseconds:0} ms");
            TestLog.Write($"[枠の遅れ] {start} → {end} / 測定 {samples} 回 / 窓の移動 {moves} 回 / 最長 {longest.TotalMilliseconds:0} ms");

            Assert.True(end.X - start.X > 200, $"窓が動いていません ({start} → {end})。");
            Assert.True(moves >= 10, $"窓が動いた回数が少なすぎて、測れていません ({moves} 回)。");
            Assert.Equal(end, Desktop.RawBoundsOf(frame));
            await AssertColoredAsync(window);

            // 直す前は 200 ms おきに合わせていた。その半分より短ければ、動きの知らせで合わせている
            Assert.True(longest < TimeSpan.FromMilliseconds(100), $"枠が最長 {longest.TotalMilliseconds:0} ms 遅れました。");

            // 動かしたあとでも、「切断」で窓と枠が消える
            await DisconnectAsync(session);
            Assert.False(Desktop.Exists(frame));
        }, hosts => hosts.Upsert(host), Passwords(host), timeoutSeconds: 180);
        RemoteSide.SignOut(host.UserName);
    }

    [RdpFact]
    public void ColorFrame_StaysUnderOtherWindows_AndShowsOnATopmostWindow()
    {
        var host = Target.Host(1, color: "#C0392B");
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        using var other = new OtherApp();
        Howdy.Run(dir, async app =>
        {
            var session = await OpenAppAsync(app, host);
            var window = RemoteAppWindows.Find()[0];
            Desktop.Front(window);
            await AssertColoredAsync(window);

            // ほかのアプリの窓を前に出してアプリの窓に重ねると、枠はその窓の上には出ない
            var cover = await other.FrontAsync();
            var bounds = Desktop.BoundsOf(window);
            Desktop.Move(cover, new Point(bounds.Left - 40, bounds.Top - 40));
            await Task.Delay(1000);
            Desktop.Shot("03-ほかの窓を重ねた枠");
            var overlap = Rectangle.Intersect(bounds, Rectangle.Inflate(Desktop.BoundsOf(cover), -12, -12));
            Assert.True(overlap.Width > 50 && overlap.Height > 50, $"窓が重なっていません ({bounds} と {Desktop.BoundsOf(cover)})。");
            using (var shot = Desktop.Capture(overlap))
            {
                Assert.Equal(0, Desktop.Count(shot, new Rectangle(Point.Empty, shot.Size), ColorTranslator.FromHtml("#C0392B")));
            }

            // 重なっていない下の辺には、枠が残っている (枠ごと消えて「上に出ない」のではない)
            var below = Rectangle.FromLTRB(bounds.Left, Math.Max(bounds.Top, Desktop.BoundsOf(cover).Bottom), bounds.Right, bounds.Bottom);
            Assert.True(below.Height > 10, "アプリの窓が、重ねた窓の下に全部隠れています。");
            using (var shot = Desktop.Capture(below))
            {
                Assert.True(Desktop.Count(shot, new Rectangle(Point.Empty, shot.Size), ColorTranslator.FromHtml("#C0392B")) > 100, "重なっていないところの枠が消えています。");
            }

            // 「常に手前」のアプリの窓でも、枠が見える
            Desktop.SetTopmost(window, true);
            await AssertColoredAsync(window);
            Desktop.SetTopmost(window, false);
            await DisconnectAsync(session);
        }, hosts => hosts.Upsert(host), Passwords(host));
        RemoteSide.SignOut(host.UserName);
    }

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

    /// <summary>コマンドの logout は、必ず確かめてから、接続先でほんとうにサインアウトする。</summary>
    [RdpFact]
    public void TypedLogout_AsksForCtrlEnter_ThenSignsOutOnTheTarget()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var session = await OpenAppAsync(app, host);
            await app.ClickToolAsync("コマンド");
            var bar = await app.CommandBarAsync();
            await Keyboard.TypeAsync($"logout {host.Title}");
            await Keyboard.PressAsync(Keys.Enter);
            Desktop.Shot("コマンド-サインアウトの確かめ");

            // Enter だけでは実行しない。Esc でやめられる
            await Keyboard.PressAsync(Keys.Enter);
            await Task.Delay(2000);
            Assert.True(session.IsConnected);
            Assert.Same(bar, app.CommandBar);
            await Keyboard.PressAsync(Keys.Escape);
            Assert.Same(bar, app.CommandBar);

            await Keyboard.PressAsync(Keys.Enter);
            await Keyboard.PressAsync(Keys.ControlKey, Keys.Enter);
            await Howdy.Until(() => RemoteSide.Find(host.UserName) is null, "接続先のセッションが終わった状態", 60);
            await Howdy.Until(() => !session.IsConnected, "howdy-rdp も切断になった状態", 20);
        }, hosts => hosts.Upsert(host), Passwords(host));
    }

    private static Dictionary<Guid, string> Passwords(HostEntry host) => new() { [host.Id] = Target.Password };

    /// <summary>ツリーの右クリックの「アプリだけ接続」から、アプリを 1 つ開く。</summary>
    internal static async Task<RdpSessionControl> OpenAppAsync(Howdy app, HostEntry host)
    {
        await PickFromTreeMenuAsync(app, host, host.Apps[0].Title);
        var session = await app.ConnectedAsync(host, appOnly: true);
        await Howdy.Until(() => RemoteAppWindows.Find().Count == 1, "アプリの窓が 1 つ出た状態", 60);
        TestLog.Write($"アプリの窓: {Desktop.Describe(RemoteAppWindows.Find()[0])} {Desktop.BoundsOf(RemoteAppWindows.Find()[0])}");
        await Task.Delay(1000);
        return session;
    }

    /// <summary>「切断」を押して、確認で OK を押す。手元のアプリの窓が消えるまで待つ。</summary>
    private static async Task DisconnectAsync(RdpSessionControl session)
    {
        await Desktop.ClickAsync(session.All<Button>().Single(b => b.Text == "切断"));
        Assert.Contains("接続先で開いたまま残ります", await Howdy.Answer(ok: true));
        await Howdy.Until(() => RemoteAppWindows.Find().Count == 0, "手元のアプリの窓が消えた状態", 20);
    }

    internal static Task ConnectWithoutAppAsync(Howdy app, HostEntry host) => PickFromTreeMenuAsync(app, host, "アプリを選ばずに接続");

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

    /// <summary>窓の四辺に、ホストの色の線が画面に出ているか (描き終わるまで少し待つ)。</summary>
    private static async Task AssertColoredAsync(IntPtr window)
    {
        var state = "";
        await Howdy.Until(() =>
        {
            var color = ColorTranslator.FromHtml("#C0392B");
            using var shot = Desktop.Capture(Desktop.BoundsOf(window));
            var (w, h) = (shot.Width, shot.Height);
            var top = Desktop.Count(shot, new Rectangle(0, 0, w, 1), color);
            var bottom = Desktop.Count(shot, new Rectangle(0, h - 1, w, 1), color);
            var left = Desktop.Count(shot, new Rectangle(0, 0, 1, h), color);
            var right = Desktop.Count(shot, new Rectangle(w - 1, 0, 1, h), color);
            var inside = Desktop.Count(shot, new Rectangle(w / 4, h / 4, w / 2, h / 2), color);
            state = $"上 {top}/{w}、下 {bottom}/{w}、左 {left}/{h}、右 {right}/{h}、中 {inside}";
            return top > w * 0.9 && bottom > w * 0.9 && left > h * 0.9 && right > h * 0.9 && inside == 0;
        }, () => $"四辺にホストの色が出ている状態 ({state})", 5);
        TestLog.Write($"[枠の色] {state}");
    }

    /// <summary>今出ている右クリックのメニュー。</summary>
    internal static ContextMenuStrip? OpenMenu(string withItem) => Desktop.Windows()
        .Select(Control.FromHandle)
        .OfType<ContextMenuStrip>()
        .FirstOrDefault(m => m.Items.Cast<ToolStripItem>().Any(i => i.Text == withItem));

    /// <summary>枠が窓とずれていた時間のうち、いちばん長く続いたもの。</summary>
    internal static (int Samples, int Moves, TimeSpan Longest) Measure(IntPtr window, IntPtr frame, CancellationToken stop)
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
