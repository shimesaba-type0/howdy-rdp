using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>
/// 本物の RDP 接続を使うテスト。接続先は同じ PC (127.0.0.2 と 127.0.0.3) で、テスト用のユーザー 2 人。
/// GitHub Actions が setup-loopback-rdp.ps1 で用意したときだけ動く。手元では動かさずに飛ばす。
/// </summary>
public sealed class RdpFactAttribute : FactAttribute
{
    public RdpFactAttribute()
    {
        // GitHub Actions では飛ばさない (用意ができていなければ、飛ばさずに失敗にする)
        if (!Target.Ready && !UiFactAttribute.OnActions)
        {
            Skip = "接続先が用意されていません (GitHub Actions でだけ動かします)。";
        }
    }
}

/// <summary>本物のマウスを動かして画面を使うテスト。手元の PC では、使っている人のマウスを奪うので飛ばす。</summary>
public sealed class UiFactAttribute : FactAttribute
{
    public static bool OnActions { get; } = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    public UiFactAttribute()
    {
        if (!OnActions)
        {
            Skip = "本物のマウスを動かすので、GitHub Actions でだけ動かします。";
        }
    }
}

internal static class Target
{
    public static string Password { get; } = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_PASSWORD") ?? "";

    /// <summary>「PC の名前\howdy」。後ろに 1 か 2 を付けるとテスト用のユーザー。</summary>
    public static string UserPrefix { get; } = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_USER_PREFIX") ?? "";

    /// <summary>アプリだけ接続で開くアプリ (接続先でのパス)。</summary>
    public static string App { get; } = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_APP") ?? "";

    public static bool Ready => Password.Length > 0 && UserPrefix.Length > 0 && App.Length > 0;

    public static HostEntry Host(int number, HostGroup? group = null, string? color = null)
    {
        if (!Ready)
        {
            throw new InvalidOperationException("接続先が用意されていません (setup-loopback-rdp.ps1 の結果が届いていません)。");
        }

        var app = new RemoteAppEntry { Name = "テスト用のアプリ", Path = App };
        return new HostEntry
        {
            DisplayName = $"server-{number:00}",
            HostName = $"127.0.0.{number + 1}",
            UserName = UserPrefix + number,
            GroupId = group?.Id,
            Color = color,
            Apps = [app],
        };
    }

    public static string AppName => Path.GetFileNameWithoutExtension(App);
}

/// <summary>電話には出るが、何も話さない接続先 (接続が「つなぎかけ」のまま止まる)。</summary>
internal sealed class SilentServer : IDisposable
{
    private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Parse("127.0.0.3"), 0);
    private readonly List<System.Net.Sockets.TcpClient> _clients = [];

    public SilentServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;

    public void Dispose()
    {
        _listener.Stop();
        lock (_clients)
        {
            _clients.ForEach(c => c.Dispose());
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                lock (_clients)
                {
                    _clients.Add(client);
                }
            }
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // 閉じた
        }
    }
}

/// <summary>デスクトップの接続で、ツリーとウィンドウの動き。</summary>
public class DesktopConnectionTests
{
    private static readonly Color Green = Color.FromArgb(0x2E, 0x8B, 0x57);
    private static readonly Color Blue = Color.FromArgb(0x25, 0x63, 0xA8);

    /// <summary>
    /// 1 台目は本物のログオンまで、2 台目は「接続中 (つなぎかけ)」で止まったまま。
    /// GitHub の Windows は、画面にいるユーザーのほかに同時に 1 人しかログオンできないため。
    /// ツリーの印とタブは、接続を始めてから切断するまでを「接続中」として扱うので、2 台目もその印になる。
    /// </summary>
    [RdpFact]
    public void Tree_ConnectsSwitchesMarksAndKeepsTheWindow()
    {
        var group = new HostGroup { Name = "本番", Color = "#8A3FA0" };
        var first = Target.Host(1, group, "#C0392B");
        using var silent = new SilentServer();
        var second = Target.Host(2, group, "#1F7A8C");
        second.Port = silent.Port;
        var idle = new HostEntry { DisplayName = "server-99", HostName = "server-99.example.invalid", UserName = "takumi", GroupId = group.Id };
        RemoteSide.SignOut(first.UserName);

        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var form = await app.OpenEmptyAsync();
            var tree = new TreeDriver(form);
            var tabs = form.Get<TabControl>("_tabs");

            // 6: ツリーのダブルクリックで、このウィンドウのタブに開く
            await tree.DoubleClickAsync(first);
            var one = await app.ConnectedAsync(first);
            Assert.Same(form, one.FindForm());
            Assert.Equal(1, tabs.TabCount);
            Assert.True(RemoteSide.Find(first.UserName) is { Active: true });
            await tree.DoubleClickAsync(second);
            await Howdy.Until(() => app.SessionOf(second) is { IsActive: true }, "2 台目がつなぎかけの状態");
            var two = app.SessionOf(second)!;
            Assert.Same(form, two.FindForm());
            Assert.Equal(2, tabs.TabCount);
            Assert.Same(two.Parent, tabs.SelectedTab);

            // 6: 接続中のホストのダブルクリックは、タブの切り替えだけ (つなぎ直さない・タブを増やさない)
            var connection = one.ConnectionId;
            await tree.DoubleClickAsync(first);
            await Howdy.Until(() => ReferenceEquals(tabs.SelectedTab, one.Parent), "1 つ目のタブが選ばれた状態");
            Assert.Equal(2, tabs.TabCount);
            Assert.Equal(connection, one.ConnectionId);
            Assert.True(one.IsConnected && two.IsActive);

            // 7: 今のタブのホストだけ青い枠、接続中のホストだけ緑の点 (画面に出ている色で確かめる)
            await Park(form);
            Desktop.Shot("07-ツリーの印");
            AssertMarks(tree, first, outline: true, dot: true);
            AssertMarks(tree, second, outline: false, dot: true);
            AssertMarks(tree, idle, outline: false, dot: false);

            // 8: « でたたむと、接続中のホストの色の四角が並び、押すとそのタブに切り替わる
            await tree.ToggleAsync();
            Assert.True(tree.IsFolded);
            await Park(form);
            Desktop.Shot("08-たたんだ帯");
            var strip = tree.Pane.Part("FoldedStrip");
            var chips = strip.Get<List<(Rectangle Rect, HostEntry Host)>>("_chips").ToList();
            Assert.Equal([first.Id, second.Id], chips.Select(c => c.Host.Id));
            using (var shot = Desktop.Capture(strip))
            {
                Assert.True(Desktop.Count(shot, chips[0].Rect, ColorTranslator.FromHtml("#C0392B")) > 30, "1 つ目の四角がホストの色ではありません。");
                Assert.True(Desktop.Count(shot, chips[1].Rect, ColorTranslator.FromHtml("#1F7A8C")) > 30, "2 つ目の四角がホストの色ではありません。");
            }

            await Desktop.ClickAsync(strip, Center(chips[1].Rect));
            await Howdy.Until(() => ReferenceEquals(tabs.SelectedTab, two.Parent), "2 つ目のタブが選ばれた状態");
            await Desktop.ClickAsync(strip, Center(chips[0].Rect));
            await Howdy.Until(() => ReferenceEquals(tabs.SelectedTab, one.Parent), "1 つ目のタブが選ばれた状態");

            // 8: » で開くと、ツリーに戻る。どちらも接続は切れない
            await tree.ToggleAsync();
            Assert.False(tree.IsFolded);
            Assert.True(one.IsConnected && two.IsActive);

            // 11: タブを全部閉じても、ウィンドウは残って案内に戻る。接続先では切断されている
            await CloseTabAsync(form, 1, confirm: false);
            Assert.Equal(1, tabs.TabCount);
            Assert.False(form.IsDisposed);
            await CloseTabAsync(form, 0, confirm: true);
            await Task.Delay(500);
            Desktop.Shot("11-全部閉じた");
            Assert.False(form.IsDisposed);
            Assert.True(form.Visible);
            Assert.True(form.Get<Label>("_emptyNote").Visible);
            Assert.Empty(app.Windows.Sessions);
            await Howdy.Until(() => RemoteSide.Find(first.UserName) is { Disconnected: true }, "接続先で切断された状態", 20);

            // 11: 残ったウィンドウから、また接続できる
            await tree.DoubleClickAsync(first);
            Assert.Same(form, (await app.ConnectedAsync(first)).FindForm());
        }, hosts =>
        {
            hosts.AddGroup(group);
            hosts.Upsert(first);
            hosts.Upsert(second);
            hosts.Upsert(idle);
        }, new Dictionary<Guid, string> { [first.Id] = Target.Password, [second.Id] = Target.Password });
    }

    /// <summary>
    /// 15: グループの設定の大きさで接続が開く。howdy-rdp の画面ではなく、接続先が受け取った大きさで確かめる。
    /// </summary>
    [RdpFact]
    public void GroupScreenSize_IsTheSizeTheTargetGets()
    {
        var parent = new HostGroup { Name = "九州", Rdp = new RdpOptions { DesktopWidth = 1280, DesktopHeight = 720 } };
        var child = new HostGroup { Name = "福岡", ParentId = parent.Id };
        var other = new HostGroup { Name = "検証ラボ", Rdp = new RdpOptions { DesktopWidth = 1366, DesktopHeight = 768 } };
        var inherits = Target.Host(1, child);
        var second = Target.Host(2, other);
        RemoteSide.SignOut(inherits.UserName);
        RemoteSide.SignOut(second.UserName);

        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            // 全体の既定値 (1920 × 1080) で開いた空のウィンドウから、親のグループの設定を受け継ぐホストへ
            var form = await app.OpenEmptyAsync();
            await new TreeDriver(form).DoubleClickAsync(inherits);
            var session = await app.ConnectedAsync(inherits);
            Desktop.Shot("15-グループの大きさ");
            await Howdy.Until(() => RemoteSide.Find(inherits.UserName)?.Display == new Size(1280, 720), () => $"接続先の画面が 1280 × 720 の状態 (今は {RemoteSide.Find(inherits.UserName)?.Display})");
            Assert.Equal(new Size(1280, 720), session.ClientSize);
            form.CloseAll();
            await Task.Delay(500);

            // 別のグループのホストを一覧の接続ボタンでつなぐと、そのグループの大きさ
            await app.SelectInListAsync(second);
            var detail = app.Main.All<HostDetailPanel>().Single();
            await Desktop.ClickAsync(detail.Part("ConnectButton"));
            session = await app.ConnectedAsync(second);
            await Howdy.Until(() => RemoteSide.Find(second.UserName)?.Display == new Size(1366, 768), () => $"接続先の画面が 1366 × 768 の状態 (今は {RemoteSide.Find(second.UserName)?.Display})");
            Assert.Equal(new Size(1366, 768), session.ClientSize);
        }, hosts =>
        {
            hosts.AddGroup(parent);
            hosts.AddGroup(child);
            hosts.AddGroup(other);
            hosts.Upsert(inherits);
            hosts.Upsert(second);
        }, new Dictionary<Guid, string> { [inherits.Id] = Target.Password, [second.Id] = Target.Password });
    }

    /// <summary>右クリックの「切断」は確かめてから切断して、タブを閉じる。ツリーでもホスト一覧でも同じ。</summary>
    [RdpFact]
    public void RightClickDisconnect_AsksFirst_ThenClosesTheTab()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var form = await app.OpenEmptyAsync();
            var tree = new TreeDriver(form);
            await tree.DoubleClickAsync(host);
            await app.ConnectedAsync(host);

            // ツリーから。キャンセルなら何も変わらない
            await tree.RightClickAsync(host);
            await ChooseAsync("切断");
            Assert.Contains($"「{host.Title}」を切断してタブを閉じますか?", await Howdy.Answer(ok: false));
            await Task.Delay(500);
            Assert.True(app.SessionOf(host) is { IsConnected: true });
            await tree.RightClickAsync(host);
            await ChooseAsync("切断");
            await Howdy.Answer(ok: true);
            await Howdy.Until(() => app.SessionOf(host) is null, "タブが閉じた状態");
            await Howdy.Until(() => RemoteSide.Find(host.UserName) is { Disconnected: true }, "接続先で切断された状態", 20);

            // つながっていないときは選べない (灰色)
            await tree.RightClickAsync(host);
            await Howdy.Until(() => AppOnlyConnectionTests.OpenMenu("切断") is not null, "メニューが出た状態");
            var menu = AppOnlyConnectionTests.OpenMenu("切断")!;
            Assert.False(menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "切断").Enabled);
            await Keyboard.PressAsync(Keys.Escape);

            // ホスト一覧から
            await tree.DoubleClickAsync(host);
            await app.ConnectedAsync(host);
            await app.SelectInListAsync(host);
            await app.RightClickInListAsync(host);
            await ChooseAsync("切断");
            await Howdy.Answer(ok: true);
            await Howdy.Until(() => app.SessionOf(host) is null, "タブが閉じた状態");
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password });
    }

    /// <summary>
    /// リモートの画面を触っているとき (キーの入力先がリモート) に、ショートカットで入力欄が出るか。
    /// 接続の設定の「Windows のキーの組み合わせ」で決まる。使い方の表と同じ。
    /// </summary>
    [RdpTheory]
    [InlineData(RdpKeyboardMode.ThisComputer)]
    [InlineData(RdpKeyboardMode.FullScreenOnly)]
    [InlineData(RdpKeyboardMode.RemoteComputer)]
    public void Shortcut_WhileTheRemoteScreenHasFocus(RdpKeyboardMode mode)
    {
        var host = Target.Host(1);
        host.Rdp = new RdpOptions { DesktopWidth = 1280, DesktopHeight = 720, KeyboardMode = mode };
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var form = await app.OpenEmptyAsync();
            await new TreeDriver(form).DoubleClickAsync(host);
            var session = await app.ConnectedAsync(host);
            await Task.Delay(3000);

            async Task<bool> OpensAsync(params Keys[] keys)
            {
                // リモートの画面の真ん中を押して、キーの入力先をリモートにする
                await Desktop.FrontAsync(form);
                var screen = session.RectangleToScreen(session.ClientRectangle);
                await Desktop.ClickScreenAsync(Center(screen));
                await Howdy.Until(() => session.ContainsFocus, "キーの入力先がリモートの画面になった状態");
                await Keyboard.PressAsync(keys);
                await Task.Delay(1000);
                var opened = app.CommandBar is not null;
                TestLog.Write($"[ショートカット] {mode}: {string.Join("+", keys)} → {(opened ? "手元に出た" : "出ない")}");
                if (opened)
                {
                    await Keyboard.PressAsync(Keys.Escape);
                    await Howdy.Until(() => app.CommandBar is null, "入力欄が閉じた状態");
                }

                return opened;
            }

            var letters = await OpensAsync(Keys.ControlKey, Keys.Menu, Keys.G);
            var settings = app.Settings.Current;
            settings.CommandKeyInUse = "Win+Ctrl+J";
            app.Settings.Save(settings);
            app.Main.GetType().GetMethod("RegisterCommandKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(app.Main, null);
            var win = await OpensAsync(Keys.LWin, Keys.ControlKey, Keys.J);
            if (mode != RdpKeyboardMode.RemoteComputer)
            {
                Assert.True(letters, "Ctrl+Alt+G が手元に届いていません。");
                Assert.True(win, "Win+Ctrl+J が手元に届いていません。");
            }
            else
            {
                // 「リモート コンピューター」では接続先に届くので、手元に出なくてよい (GitHub の Windows では、どちらも出なかった)。
                // 使い方に書いたとおり、ほかのウィンドウを押してからなら出る
                using var other = new OtherApp();
                await other.FrontAsync();
                await Keyboard.PressAsync(Keys.LWin, Keys.ControlKey, Keys.J);
                await app.CommandBarAsync();
                await Keyboard.PressAsync(Keys.Escape);
            }

            Assert.True(session.IsConnected);
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password }, name: $"Shortcut-{mode}");
    }

    /// <summary>出ている右クリックのメニューから選ぶ。</summary>
    internal static async Task ChooseAsync(string text)
    {
        await Howdy.Until(() => AppOnlyConnectionTests.OpenMenu(text) is not null, $"「{text}」のあるメニューが出た状態");
        await Desktop.ClickAsync(AppOnlyConnectionTests.OpenMenu(text)!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == text));
    }

    internal static Point Center(Rectangle r) => new(r.Left + (r.Width / 2), r.Top + (r.Height / 2));

    /// <summary>マウスをツリーから外す (乗っている行の色で、印の色が変わらないように)。</summary>
    private static async Task Park(Form form)
    {
        Cursor.Position = new Point(form.Left + (form.Width / 2), form.Bottom - 60);
        await Task.Delay(400);
    }

    private static void AssertMarks(TreeDriver tree, HostEntry host, bool outline, bool dot)
    {
        var row = tree.RectOf(tree.IndexOf(host));
        using var shot = Desktop.Capture(tree.Canvas);

        // 青い枠は行の幅いっぱいの線、緑の点は行の右端の 8 px の丸
        var blue = Desktop.Count(shot, row, Blue);
        var green = Desktop.Count(shot, new Rectangle(row.Right - 30, row.Top, 30, row.Height), Green);
        Assert.True(outline ? blue > 200 : blue == 0, $"{host.Title} の青い枠: {blue} 点 (枠は{(outline ? "出る" : "出ない")}はず)");
        Assert.True(dot ? green > 20 : green == 0, $"{host.Title} の緑の点: {green} 点 (点は{(dot ? "出る" : "出ない")}はず)");
    }

    /// <summary>上のつまみの ▾ でバーを出し、タブの中ボタンのクリックで閉じる。</summary>
    internal static async Task CloseTabAsync(SessionForm form, int index, bool confirm)
    {
        var bar = await OpenBarAsync(form);
        await Desktop.ClickAsync(bar, Center(bar.Chips.Single(c => c.Id == "tab" && c.Index == index).Bounds), button: MouseButtons.Middle);
        if (confirm)
        {
            Assert.Contains("切断してタブを閉じますか", await Howdy.Answer(ok: true));
        }

        await Task.Delay(500);
    }

    /// <summary>つまみの ▾ でバーを出す (たたまれていたら、マウスを乗せて開いてから)。</summary>
    internal static async Task<ChipBar> OpenBarAsync(SessionForm form)
    {
        var overlay = form.Get<SessionOverlay>("_overlay");
        if (!overlay.BarShown)
        {
            await ClickHandleAsync(form, "open");
            await Howdy.Until(() => overlay.BarShown, "バーが出た状態");
        }

        await Task.Delay(200);
        return overlay.Get<ChipBar>("_barChips");
    }

    /// <summary>つまみのボタン (keys・pin・open) を押す。</summary>
    internal static async Task ClickHandleAsync(SessionForm form, string id)
    {
        await Desktop.FrontAsync(form);
        var handle = form.Get<SessionOverlay>("_overlay").Get<ChipBar>("_handleChips");
        Cursor.Position = handle.PointToScreen(new Point(handle.Width / 2, 3));
        await Howdy.Until(() => handle.Chips.Any(c => c.Id == id), "つまみが開いた状態");
        await Task.Delay(200);
        await Desktop.ClickAsync(handle, Center(handle.Chips.Single(c => c.Id == id).Bounds));
    }
}
