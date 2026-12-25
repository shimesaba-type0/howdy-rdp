using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>セッションのウィンドウ。つまみとバー、タブの切り離し、つながらないとき・切れたときの画面。</summary>
public class SessionWindowTests
{
    private readonly HostGroup _group = new() { Name = "本番", Color = "#8A3FA0" };

    /// <summary>接続はつなぎかけのまま (相手が返事をしない) で、つまみとバーの動きを試す。</summary>
    [UiFact]
    public void Handle_FoldsPinsAndDrags_AndTabsMoveToAnotherWindowAndBack()
    {
        using var silent = new SilentServer();
        HostEntry[] hosts = [.. new[] { "web01", "web02", "web03" }.Select((name, i) => new HostEntry
        {
            DisplayName = name,
            HostName = "127.0.0.3",
            Port = silent.Port,
            UserName = "takumi",
            GroupId = _group.Id,
            Color = i == 0 ? "#C0392B" : null,
        })];
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var form = await app.OpenEmptyAsync();
            var tree = new TreeDriver(form);
            foreach (var host in hosts)
            {
                await tree.DoubleClickAsync(host);
                await Howdy.Until(() => app.SessionOf(host) is { IsActive: true }, $"{host.Title} への接続を始めた状態");
            }

            var tabs = form.Get<TabControl>("_tabs");
            var overlay = form.Get<SessionOverlay>("_overlay");
            var handle = overlay.Get<ChipBar>("_handleChips");
            var remote = app.SessionOf(hosts[2])!.ClientSize;

            // さわらないでいると細い線にたたみ、乗せると戻る
            Away(form);
            await Howdy.Until(() => overlay.Get<bool>("_folded"), "つまみがたたまれた状態", 6);
            var thin = handle.Height;
            Desktop.Shot("つまみ-たたんだ");
            Cursor.Position = handle.PointToScreen(new Point(handle.Width / 2, 3));
            await Howdy.Until(() => !overlay.Get<bool>("_folded") && handle.Height > thin * 2, "つまみが戻った状態");

            // ▾ でバーが降りる。リモートの画面の大きさは変わらない。離れると閉じる
            await DesktopConnectionTests.OpenBarAsync(form);
            Desktop.Shot("つまみ-バー");
            Assert.Equal(remote, app.SessionOf(hosts[2])!.ClientSize);
            Away(form);
            await Howdy.Until(() => !overlay.BarShown, "バーが閉じた状態", 5);

            // 固定すると、離れても閉じない。もう一度押すと、離れたときに閉じる
            await DesktopConnectionTests.ClickHandleAsync(form, "pin");
            Away(form);
            await Task.Delay(4000);
            Assert.True(overlay.BarShown);
            Assert.False(overlay.Get<bool>("_folded"));
            await DesktopConnectionTests.ClickHandleAsync(form, "pin");
            Away(form);
            await Howdy.Until(() => !overlay.BarShown, "固定をやめてバーが閉じた状態", 5);

            // バーのタブを押すと切り替わり、タイトルと線の色も変わる
            var bar = await DesktopConnectionTests.OpenBarAsync(form);
            await Desktop.ClickAsync(bar, TabAt(bar, 0));
            await Howdy.Until(() => tabs.SelectedIndex == 0, "1 つ目のタブが選ばれた状態");
            Assert.StartsWith("[本番] web01", form.Text);
            Assert.Equal(ColorTranslator.FromHtml("#C0392B").ToArgb(), form.Get<Panel>("_line").BackColor.ToArgb());

            // タイトル バーはグループの色で塗られている
            Desktop.Shot("タイトルバーの色");
            using (var shot = Desktop.Capture(new Rectangle(form.Left + (form.Width / 2), form.Top + 8, 200, 12)))
            {
                Assert.True(Desktop.Count(shot, new Rectangle(Point.Empty, shot.Size), ColorTranslator.FromHtml("#8A3FA0")) > shot.Width * shot.Height / 2, "タイトル バーがグループの色ではありません。");
            }

            // つまんで左右に動かせる。右の端まで引いても、はみ出さない
            var window = handle.FindForm()!;
            var before = window.Left;
            await DragHandleAsync(form, handle, -200);
            Assert.InRange(before - window.Left, 180, 220);
            await DragHandleAsync(form, handle, 3000);
            var area = tabs.RectangleToScreen(tabs.ClientRectangle);
            Assert.InRange(window.Right, area.Right - 20, area.Right);

            // 中ボタンで閉じる
            bar = await DesktopConnectionTests.OpenBarAsync(form);
            await Desktop.ClickAsync(bar, TabAt(bar, 2), button: MouseButtons.Middle);
            await Howdy.Until(() => tabs.TabCount == 2 && app.SessionOf(hosts[2]) is null, "3 つ目のタブが閉じた状態");

            // 右クリックから別のウィンドウへ。つなぎ直さない
            var session = app.SessionOf(hosts[1])!;
            var connection = session.ConnectionId;
            bar = await DesktopConnectionTests.OpenBarAsync(form);
            await Desktop.ClickAsync(bar, TabAt(bar, 1), button: MouseButtons.Right);
            await FormDriver.ChooseAsync("別のウィンドウで開く");
            await Howdy.Until(() => Howdy.SessionForms.Count == 2 && session.FindForm() != form, "2 枚目のウィンドウに移った状態");
            Assert.Equal(1, tabs.TabCount);
            Desktop.Shot("つまみ-別のウィンドウ");
            var second = (SessionForm)session.FindForm()!;

            // バーの「メインのウィンドウに戻す」で戻り、空になったウィンドウは閉じる
            bar = await DesktopConnectionTests.OpenBarAsync(second);
            await Desktop.ClickAsync(bar, DesktopConnectionTests.Center(bar.Chips.Single(c => c.Id == "back").Bounds));
            await Howdy.Until(() => Howdy.SessionForms.Count == 1 && session.FindForm() == form, "メインに戻った状態");
            Assert.Equal(2, tabs.TabCount);

            // コマンドの popout と popin でも同じ
            await app.ClickToolAsync("コマンド");
            await app.CommandBarAsync();
            await Keyboard.TypeAsync("popout web02");
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => Howdy.SessionForms.Count == 2, "popout で別のウィンドウに出た状態");
            await app.ClickToolAsync("コマンド");
            await app.CommandBarAsync();
            await Keyboard.TypeAsync("popin web02");
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => Howdy.SessionForms.Count == 1 && session.FindForm() == form, "popin で戻った状態");
            Assert.True(session.IsActive);
            Assert.Equal(connection, session.ConnectionId);
        }, repo =>
        {
            repo.AddGroup(_group);
            foreach (var host in hosts)
            {
                repo.Upsert(host);
            }
        }, hosts.ToDictionary(h => h.Id, _ => "not-used"));
    }

    /// <summary>接続の設定が、そのまま RDP コントロールに渡っている (既定と逆の値にして、つなぎかけたところで読む)。</summary>
    [UiFact]
    public void ConnectionSettings_AreHandedToTheRdpControl()
    {
        using var silent = new SilentServer();
        HostEntry Make(string name, RdpOptions? rdp) => new() { DisplayName = name, HostName = "127.0.0.3", Port = silent.Port, UserName = @"CORP\takumi", Rdp = rdp };
        var plain = Make("default", null);
        var other = Make("other", new RdpOptions
        {
            ColorDepth = 16,
            AudioMode = RdpAudioMode.DoNotPlay,
            AudioCapture = true,
            KeyboardMode = RdpKeyboardMode.RemoteComputer,
            RedirectClipboard = false,
            RedirectPrinters = false,
            RedirectDrives = true,
            RedirectSmartCards = false,
            BitmapCache = false,
            AutoReconnect = false,
        });
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            foreach (var host in new[] { plain, other })
            {
                await tree.DoubleClickAsync(host);
                await Howdy.Until(() => app.SessionOf(host) is { IsActive: true }, $"{host.Title} への接続を始めた状態");
                var options = host.Rdp ?? new RdpOptions();
                var rdp = app.SessionOf(host)!.Get<object>("_rdp");
                Assert.Equal("127.0.0.3", Read(rdp, "Server"));
                Assert.Equal("takumi", Read(rdp, "UserName"));
                Assert.Equal("CORP", Read(rdp, "Domain"));
                Assert.Equal(options.ColorDepth, Number(rdp, "ColorDepth"));
                Assert.Equal(silent.Port, Number(rdp, "AdvancedSettings9", "RDPPort"));
                Assert.Equal(options.RedirectClipboard, Flag(rdp, "AdvancedSettings9", "RedirectClipboard"));
                Assert.Equal(options.RedirectPrinters, Flag(rdp, "AdvancedSettings9", "RedirectPrinters"));
                Assert.Equal(options.RedirectDrives, Flag(rdp, "AdvancedSettings9", "RedirectDrives"));
                Assert.Equal(options.RedirectSmartCards, Flag(rdp, "AdvancedSettings9", "RedirectSmartCards"));
                Assert.Equal(options.AudioCapture, Flag(rdp, "AdvancedSettings9", "AudioCaptureRedirectionMode"));
                Assert.Equal(options.BitmapCache, Flag(rdp, "AdvancedSettings9", "BitmapPeristence"));
                Assert.Equal(options.AutoReconnect, Flag(rdp, "AdvancedSettings9", "EnableAutoReconnect"));
                Assert.Equal((int)options.AudioMode, Number(rdp, "SecuredSettings2", "AudioRedirectionMode"));
                Assert.Equal((int)options.KeyboardMode, Number(rdp, "SecuredSettings2", "KeyboardHookMode"));

                // パスワード違いのときに、Windows の資格情報の画面 (Hello を通らない) を出さない。NLA を使い、確かめられない相手は警告する
                Assert.True(Flag(rdp, "AdvancedSettings9", "EnableCredSspSupport"));
                Assert.Equal(2, Number(rdp, "AdvancedSettings9", "AuthenticationLevel"));

                // 管理用セッションは、頼んだときだけ
                Assert.False(Flag(rdp, "AdvancedSettings9", "ConnectToAdministerServer"));
            }
        }, repo =>
        {
            repo.Upsert(plain);
            repo.Upsert(other);
        }, new Dictionary<Guid, string> { [plain.Id] = "not-used", [other.Id] = "not-used" });
    }

    private static object? Read(object target, params string[] path)
    {
        var type = target.GetType();
        object? value = target;
        foreach (var name in path)
        {
            var property = type.GetProperty(name)
                ?? type.GetInterfaces().Select(i => i.GetProperty(name)).FirstOrDefault(p => p is not null)
                ?? throw new MissingMemberException(type.Name, name);
            value = property.GetValue(value);
            type = property.PropertyType;
        }

        return value;
    }

    private static int Number(object target, params string[] path) => Convert.ToInt32(Read(target, path), System.Globalization.CultureInfo.InvariantCulture);

    internal static bool Flag(object target, params string[] path) => Read(target, path) is bool flag ? flag : Number(target, path) != 0;

    [RdpFact]
    public void DetachingAndResizing_KeepTheConnection_AndKeysReachTheTarget()
    {
        var host = Target.Host(1);
        using var silent = new SilentServer();
        var other = Target.Host(2);
        other.Port = silent.Port;
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var form = await app.OpenEmptyAsync();
            var tree = new TreeDriver(form);
            await tree.DoubleClickAsync(host);
            var session = await app.ConnectedAsync(host);
            var id = RemoteSide.Find(host.UserName)!.Id;

            // 「キー ▾」から送ると、接続先に届く (手元のタスク マネージャーではなく、接続先のユーザーのもの)
            await DesktopConnectionTests.ClickHandleAsync(form, "keys");
            await FormDriver.ChooseAsync("Ctrl + Shift + Esc (タスク マネージャー)");
            await Howdy.Until(() => RemoteSide.ProcessesOf(host.UserName, "Taskmgr").Count > 0, "接続先でタスク マネージャーが動いた状態", 30);

            // Ctrl + Alt + Del の画面は、接続先では LogonUI が出す (サインインの画面と同じなので、先にそれが終わるのを待つ)
            await Howdy.Until(() => RemoteSide.ProcessesOf(host.UserName, "LogonUI").Count == 0, "接続先でサインインの画面が終わった状態", 30);
            await DesktopConnectionTests.ClickHandleAsync(form, "keys");
            await FormDriver.ChooseAsync("Ctrl + Alt + Del");
            await Howdy.Until(() => RemoteSide.ProcessesOf(host.UserName, "LogonUI").Count > 0, "接続先で Ctrl + Alt + Del の画面が出た状態", 30);
            Desktop.Shot("キー-CtrlAltDel");
            for (var i = 0; i < 20 && RemoteSide.ProcessesOf(host.UserName, "LogonUI").Count > 0; i++)
            {
                // 出てすぐは、まだキーを受け取らないことがある
                await Keyboard.PressAsync(Keys.Escape);
                await Task.Delay(1000);
            }

            await Howdy.Until(() => RemoteSide.ProcessesOf(host.UserName, "LogonUI").Count == 0, "接続先で Ctrl + Alt + Del の画面が閉じた状態", 30);

            // ウィンドウの大きさを変えると、接続先の画面もその大きさになる (つなぎ直さない)
            using var remote = new RemoteSizeWatch(session);
            form.Size = new Size(1300, 800);
            await Howdy.Until(() => remote.Last == Even(session.ClientSize), () => $"接続先の画面が {Even(session.ClientSize)} の状態 (接続先からの知らせ: {remote.Last})", 30);

            // 別のウィンドウに出しても、つながったまま
            await tree.DoubleClickAsync(other);
            await Howdy.Until(() => app.SessionOf(other) is { IsActive: true }, "2 台目への接続を始めた状態");
            var connection = session.ConnectionId;
            var bar = await DesktopConnectionTests.OpenBarAsync(form);
            await Desktop.ClickAsync(bar, TabAt(bar, 0));
            await Howdy.Until(() => form.Get<TabControl>("_tabs").SelectedIndex == 0, "1 つ目のタブが選ばれた状態");
            bar = await DesktopConnectionTests.OpenBarAsync(form);
            await Desktop.ClickAsync(bar, DesktopConnectionTests.Center(bar.Chips.Single(c => c.Id == "detach").Bounds));
            await Howdy.Until(() => Howdy.SessionForms.Count == 2 && session.FindForm() != form, "2 枚目のウィンドウに移った状態");
            var second = (SessionForm)session.FindForm()!;
            second.Size = new Size(1500, 900);
            await Howdy.Until(() => remote.Last == Even(session.ClientSize), () => $"接続先の画面が {Even(session.ClientSize)} の状態 (接続先からの知らせ: {remote.Last})", 30);
            Desktop.Shot("別のウィンドウ-接続中");
            Assert.True(session.IsConnected);
            Assert.Equal(connection, session.ConnectionId);
            Assert.True(RemoteSide.Find(host.UserName) is { Active: true });
            Assert.Equal(id, RemoteSide.Find(host.UserName)!.Id);
        }, hosts =>
        {
            hosts.Upsert(host);
            hosts.Upsert(other);
        }, new Dictionary<Guid, string> { [host.Id] = Target.Password, [other.Id] = Target.Password });
        RemoteSide.SignOut(host.UserName);
    }

    [RdpFact]
    public void WrongPassword_IsToldAndFixedFromTheTab_ThenConnects()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.SelectInListAsync(host);
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => app.SessionOf(host) is { IsActive: false, LastDisconnectReason: not 0 }, "つながらずに終わった状態", 60);
            var session = app.SessionOf(host)!;
            Desktop.Shot("パスワード違い");
            Assert.Contains("このパスワードではログオンできませんでした", session.Get<Label>("_overlay").Text);
            Assert.EndsWith("(切断)", Assert.IsType<TabPage>(session.Parent).Text);
            Assert.Null(RemoteSide.Find(host.UserName));

            // タブの「ホストの設定を編集」で入れ直す。保存だけで、接続はまだ始めない
            var asked = app.Keys.AskedCount;
            await Desktop.ClickAsync(session.Get<Button>("_editButton"));
            var edit = await Howdy.FormOf<HostEditForm>();
            await edit.Get<TextBox>("_password").RetypeAsync(Target.Password);
            await edit.PressAndCloseAsync("保存");
            await Howdy.Until(() => app.Keys.AskedCount > asked, "保存のために Hello を聞いた状態");
            await Task.Delay(500);
            Assert.False(session.IsActive);

            // 再接続で、同じタブにつながる
            await ReconnectAsync(session);
            Assert.Same(session, await app.ConnectedAsync(host));
            Assert.True(RemoteSide.Find(host.UserName) is { Active: true });

            // ログには、失敗と入れ直しと成功が残る。パスワードは残らない
            var log = ConnectionLogQuery.ReadDirectory(dir.Paths.LogsDirectory, out _).Select(r => r.Entry).ToList();
            Assert.Contains(log, e => e is { Event: ConnectionEvents.Failed, LogonFailure: not null });
            Assert.Contains(log, e => e.Event == ConnectionEvents.PasswordReentered);
            Assert.Equal(ConnectionEvents.Connected, log[^1].Event);
            HostListTests.AssertNotOnDisk(dir, Target.Password);
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = "Wrong-password-1" });
        RemoteSide.SignOut(host.UserName);
    }

    [RdpFact]
    public void WithoutASavedPassword_AsksSavesAndConnects_ThenReconnectsAfterTheTargetSignsOut()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.SelectInListAsync(host);
            await Keyboard.PressAsync(Keys.Enter);
            var prompt = await Howdy.FormOf<PasswordPromptForm>();
            Assert.Contains(prompt.All<Label>(), l => l.Text == $"{host.Title} のパスワードはまだ保存されていません。");

            // 空のままでは進まない
            await prompt.PressAsync("接続");
            Assert.Contains("パスワードを入れてください。", await Howdy.Answer(ok: true));
            await prompt.Get<TextBox>("_password").RetypeAsync(Target.Password);
            await prompt.PressAsync("接続");
            Assert.Contains("はじめて内蔵に保存するので", await Howdy.Answer(ok: true));
            var session = await app.ConnectedAsync(host);
            Assert.True(app.Vault.HasPassword(host.Id));

            // ホスト一覧の詳細に「接続中」が出る
            var detail = app.Main.All<HostDetailPanel>().Single();
            await Howdy.Until(() => detail.Detail is { Connected: true }, "詳細が接続中になった状態");
            Assert.Equal("接続中 1", app.Main.Get<ToolStripStatusLabel>("_connectedChip").Text);

            // 接続先でサインアウトすると、タブは残って「再接続」が出る
            RemoteSide.SignOut(host.UserName);
            await Howdy.Until(() => session is { IsConnected: false, IsActive: false } && session.Get<Button>("_reconnectButton").Visible, "切断の画面が出た状態", 30);
            Desktop.Shot("切断されたタブ");
            Assert.Equal("再接続", session.Get<Button>("_reconnectButton").Text);
            Assert.False(session.Get<Button>("_editButton").Visible);
            await Howdy.Until(() => detail.Detail is { Connected: false }, "詳細の接続中が消えた状態");
            await ReconnectAsync(session);
            Assert.Same(session, await app.ConnectedAsync(host));

            // 起きた順にログに残る
            var events = ConnectionLogQuery.ReadDirectory(dir.Paths.LogsDirectory, out _).Select(r => r.Entry.Event)
                .Where(e => e is not (ConnectionEvents.ServerWarningShown or ConnectionEvents.ServerWarningClosed)).ToList();
            Assert.Equal(
                [
                    ConnectionEvents.Connecting, ConnectionEvents.Reached, ConnectionEvents.Connected, ConnectionEvents.Disconnected,
                    ConnectionEvents.Connecting, ConnectionEvents.Reached, ConnectionEvents.Connected,
                ],
                events);
        }, hosts => hosts.Upsert(host));
        RemoteSide.SignOut(host.UserName);
    }

    /// <summary>
    /// 右クリックから管理用セッションでつなぐ。タブの「再接続」では管理用のまま、ふつうにつなぎ直すとふつうの接続に戻る。
    /// 接続先は共用サーバー (RD セッション ホスト) ではないので、ライセンスや振り分けの扱いが変わるところは見ていない。
    /// </summary>
    [RdpFact]
    public void AdminSession_StaysOnReconnect_AndAnOrdinaryConnectGoesBack()
    {
        var host = Target.Host(1);
        RemoteSide.SignOut(host.UserName);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            await tree.RightClickAsync(host);
            await Task.Delay(500);
            Desktop.Shot("右クリック-つながっていないとき");
            await DesktopConnectionTests.ChooseAsync(HostMenuState.AdminText);
            var session = await app.ConnectedAsync(host);
            AssertAdmin(session, true, $"{host.Title} (管理用)");
            Desktop.Shot("管理用セッション");

            // つながっている間は選べない
            await tree.RightClickAsync(host);
            await Howdy.Until(() => AppOnlyConnectionTests.OpenMenu(HostMenuState.AdminText) is not null, "メニューが出た状態");
            Assert.False(AppOnlyConnectionTests.OpenMenu(HostMenuState.AdminText)!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == HostMenuState.AdminText).Enabled);
            await Keyboard.PressAsync(Keys.Escape);

            await SignOutAsync(session);
            Assert.Equal($"{host.Title} (管理用) (切断)", Assert.IsType<TabPage>(session.Parent).Text);
            await ReconnectAsync(session);
            Assert.Same(session, await app.ConnectedAsync(host));
            AssertAdmin(session, true, $"{host.Title} (管理用)");

            await SignOutAsync(session);
            await tree.DoubleClickAsync(host);
            Assert.Same(session, await app.ConnectedAsync(host));
            AssertAdmin(session, false, host.Title);

            var starts = ConnectionLogQuery.ReadDirectory(dir.Paths.LogsDirectory, out _).Select(r => r.Entry).Where(e => e.Event == ConnectionEvents.Connecting);
            Assert.Equal(["管理用セッション", "管理用セッション", null], starts.Select(e => e.Message));
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password });
        RemoteSide.SignOut(host.UserName);

        async Task SignOutAsync(RdpSessionControl session)
        {
            RemoteSide.SignOut(host.UserName);
            await Howdy.Until(() => session is { IsConnected: false, IsActive: false } && session.Get<Button>("_reconnectButton").Visible, "切断の画面が出た状態", 30);
        }

        static void AssertAdmin(RdpSessionControl session, bool admin, string tab)
        {
            Assert.Equal(admin, session.IsAdmin);
            Assert.Equal(admin, Flag(session.Get<object>("_rdp"), "AdvancedSettings9", "ConnectToAdministerServer"));
            Assert.Equal(tab, Assert.IsType<TabPage>(session.Parent).Text);
        }
    }

    /// <summary>タブの「再接続」を押して、新しい接続が始まるのを待つ。</summary>
    private static async Task ReconnectAsync(RdpSessionControl session)
    {
        var before = session.ConnectionId;
        await Desktop.ClickAsync(session.Get<Button>("_reconnectButton"));
        await Howdy.Until(() => session.ConnectionId != before && session.IsActive, "新しい接続が始まった状態");
    }

    /// <summary>リモートの画面の幅は偶数にする決まり。</summary>
    private static Size Even(Size size) => new(size.Width & ~1, size.Height);

    private static Point TabAt(ChipBar bar, int index) => DesktopConnectionTests.Center(bar.Chips.Single(c => c.Id == "tab" && c.Index == index).Bounds);

    /// <summary>マウスを、つまみから離れたところ (ウィンドウの下のほう) に置く。</summary>
    private static void Away(SessionForm form) => Cursor.Position = new Point(form.Left + (form.Width / 2), form.Bottom - 80);

    private static async Task DragHandleAsync(SessionForm form, ChipBar handle, int delta)
    {
        await Desktop.FrontAsync(form);
        Cursor.Position = handle.PointToScreen(new Point(handle.Width / 2, 3));
        await Howdy.Until(() => handle.Chips.Any(c => c.Id == "grip"), "つまみが開いた状態");
        await Task.Delay(300);
        var from = handle.PointToScreen(DesktopConnectionTests.Center(handle.Chips.Single(c => c.Id == "grip").Bounds));
        await Desktop.DragAsync(from, new Point(Math.Min(from.X + delta, SystemInformation.VirtualScreen.Right - 2), from.Y));
    }

    /// <summary>
    /// 接続先が「画面の大きさをこう変えた」と知らせてきた大きさ。頼んだ大きさではなく、RDP コントロールに接続先から届いたもの。
    /// (接続先の Windows に聞ける大きさは、つないだときのもので、途中で変わらない)
    /// </summary>
    private sealed class RemoteSizeWatch : IDisposable
    {
        private readonly object _rdp;
        private readonly System.Reflection.EventInfo _event;
        private readonly Delegate _handler;

        public RemoteSizeWatch(RdpSessionControl session)
        {
            _rdp = session.Get<object>("_rdp");
            _event = _rdp.GetType().GetEvent("OnRemoteDesktopSizeChange") ?? throw new MissingMemberException("OnRemoteDesktopSizeChange");
            _handler = Delegate.CreateDelegate(_event.EventHandlerType!, this, GetType().GetMethod(nameof(Changed), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!);
            _event.AddEventHandler(_rdp, _handler);
        }

        public Size Last { get; private set; }

        public void Dispose() => _event.RemoveEventHandler(_rdp, _handler);

        private void Changed(object sender, object e)
        {
            Last = new Size(e.Get<int>("width"), e.Get<int>("height"));
            TestLog.Write($"[接続先の大きさ] {Last}");
        }
    }
}
