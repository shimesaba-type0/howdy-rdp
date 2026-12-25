using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using HowdyRdp.App.Forms;
using HowdyRdp.App.KeePassXc;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>パスワードの保管先に KeePassXC を選ぶ画面と、その接続。KeePassXC は代わりのもの (<see cref="FakeKeePassXc"/>)。</summary>
public class KeePassXcTests
{
    private readonly HostGroup _group = new() { Name = "本番" };
    private readonly HostEntry _a = new() { DisplayName = "server-a", HostName = "127.0.0.3", UserName = "takumi" };

    private void Seed(HostRepository hosts)
    {
        hosts.AddGroup(_group);
        _a.GroupId = _group.Id;
        hosts.Upsert(_a);
    }

    /// <summary>設定で切り替えると、一度だけロックをすすめる。断っても使えて、Hello は出ない。戻せば内蔵のパスワードで接続できる。</summary>
    [UiFact]
    public void Settings_SwitchesEveryHost_AndBack()
    {
        using var silent = new SilentServer();
        _a.Port = silent.Port;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            app.KeePassXc.Running = true;
            app.KeePassXc.Add("rdp://127.0.0.3", "takumi", "pw");
            await app.SelectInListAsync(_a);
            Assert.Equal("内蔵 (Windows Hello で保護)", SourceText(app));

            await SwitchAsync(app, "KeePassXC (KeePassXC のロックと確認の画面で守る)");
            Assert.Contains("起動時のロックをオンにするのがおすすめ", await AnswerAdviceAsync(yes: false));
            Assert.Equal(CredentialSourceKind.KeePassXc, app.Settings.Current.DefaultSource);
            Assert.Equal("本人確認: KeePassXC", app.Main.Get<ToolStripStatusLabel>("_helloChip").Text);
            await app.SelectInListAsync(_a);
            Assert.Equal("KeePassXC (全体の既定)", SourceText(app));
            Desktop.Shot("KeePassXC-詳細");

            var asked = app.Keys.AskedCount;
            await StartAsync(app, _a);
            Assert.Equal(asked, app.Keys.AskedCount);
            Assert.Contains($"get-logins rdp://127.0.0.3:{silent.Port}", app.KeePassXc.Requests);
            app.Windows.CloseAll();

            // 戻すと、残しておいた内蔵のパスワードで接続する
            await SwitchAsync(app, "内蔵 (Windows Hello で守る)");
            var requests = app.KeePassXc.Requests.Count;
            await StartAsync(app, _a);
            Assert.Equal(asked + 1, app.Keys.AskedCount);
            Assert.Equal(requests, app.KeePassXc.Requests.Count);
            app.Windows.CloseAll();

            // もう一度選んでも、ロックはもうすすめない
            await SwitchAsync(app, "KeePassXC (KeePassXC のロックと確認の画面で守る)");
            await Task.Delay(500);
            Assert.Empty(Desktop.Dialogs());
        }, Seed, new Dictionary<Guid, string> { [_a.Id] = "stored" });
    }

    /// <summary>「はい」なら、起動時のロックの画面が開く。</summary>
    [UiFact]
    public void Advice_Yes_OpensTheLockScreen()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await SwitchAsync(app, "KeePassXC (KeePassXC のロックと確認の画面で守る)");
            await AnswerAdviceAsync(yes: true);
            var form = await Howdy.FormOf<LockForm>();
            await form.PressAndCloseAsync("キャンセル");
        }, Seed);
    }

    /// <summary>グループで決めて、ホストの編集で「親の設定を使う」に出て、ホストだけ内蔵にもできる。</summary>
    [UiFact]
    public void GroupAndHost_CanChooseTheirOwn()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.ClickToolAsync("グループ…");
            var groups = await Howdy.FormOf<GroupsForm>();
            var list = groups.All<ListView>().Single();
            Assert.Equal("(内蔵)", list.ItemOf("本番").SubItems[3].Text);
            await list.SelectAsync("本番");
            await groups.PressAsync("接続の設定…");
            var edit = await Howdy.FormOf<GroupRdpForm>();
            Choose(edit, "KeePassXC");
            Desktop.Shot("KeePassXC-グループ");
            await edit.PressAndCloseAsync("OK");
            Assert.Equal("KeePassXC", list.ItemOf("本番").SubItems[3].Text);
            await groups.PressAndCloseAsync("閉じる");
            await AnswerAdviceAsync(yes: false);

            await app.SelectInListAsync(_a);
            Assert.Equal("KeePassXC (グループ「本番」の設定)", SourceText(app));
            await app.ClickToolAsync("編集 (F2)");
            var host = await Howdy.FormOf<HostEditForm>();
            var box = host.All<CredentialSourceBox>().Single();
            Assert.Equal("親の設定を使う (今はグループ「本番」の設定: KeePassXC)", box.Text);
            Assert.True(host.All<TextBox>().Single(t => t.Text == "rdp://127.0.0.3").Visible);
            Assert.DoesNotContain(host.All<TextBox>(), t => t.UseSystemPasswordChar && t.Visible);
            Desktop.Shot("KeePassXC-ホストの編集");

            // グループを外すと、その場で全体の既定になり、パスワードの欄が出る
            var group = host.All<ComboBox>().Single(c => c != box && c.Text == "本番");
            group.SelectedIndex = 0;
            Assert.Equal("親の設定を使う (今は全体の既定: 内蔵)", box.Text);
            Assert.Contains(host.All<TextBox>(), t => t.UseSystemPasswordChar && t.Visible);
            group.SelectedIndex = 1;

            Choose(host, "内蔵 (Windows Hello)");
            await host.PressAndCloseAsync("保存");
            Assert.Equal(CredentialSourceKind.BuiltIn, app.Hosts.Find(_a.Id)!.OwnSource);
            await app.SelectInListAsync(_a);
            Assert.Equal("内蔵 (Windows Hello で保護)", SourceText(app));
        }, Seed);
    }

    /// <summary>KeePassXC の返事を待つ間は小さなウィンドウが出て、「やめる」で止まる。</summary>
    [UiFact]
    public void Waiting_CanBeStopped()
    {
        using var silent = new SilentServer();
        _a.Port = silent.Port;
        _a.OwnSource = CredentialSourceKind.KeePassXc;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var answer = new TaskCompletionSource();
            app.KeePassXc.Running = true;
            app.KeePassXc.Add("rdp://127.0.0.3", "takumi", "pw");
            app.KeePassXc.AnswerAfter = answer.Task;

            await app.SelectInListAsync(_a);
            await Keyboard.PressAsync(Keys.Enter);
            var wait = await Howdy.FormOf<KeePassXcWaitForm>();
            Assert.True(Desktop.IsFront(app.Main)); // 入力の先を奪わない
            Desktop.Shot("KeePassXC-待っている");
            await wait.PressAndCloseAsync("やめる");
            await Howdy.Until(() => app.Main.Get<ToolStripStatusLabel>("_status").Text!.Contains("やめました"), "やめたと出た状態");
            Assert.Null(app.SessionOf(_a));

            // 答えが来れば閉じて、そのまま接続する
            answer = new TaskCompletionSource();
            app.KeePassXc.AnswerAfter = answer.Task;
            await app.SelectInListAsync(_a);
            await Keyboard.PressAsync(Keys.Enter);
            wait = await Howdy.FormOf<KeePassXcWaitForm>();
            answer.SetResult();
            await wait.ClosedAsync();
            await StartedAsync(app, _a);
        }, Seed);
    }

    /// <summary>当たるエントリが複数なら選んでもらう。「次からも」なら、もう聞かない。</summary>
    [UiFact]
    public void SeveralEntries_AreChosenOnce()
    {
        using var silent = new SilentServer();
        _a.Port = silent.Port;
        _a.UserName = "";
        _a.OwnSource = CredentialSourceKind.KeePassXc;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            app.KeePassXc.Running = true;
            app.KeePassXc.Add("rdp://127.0.0.3", "takumi", "pw-1", "一般");
            app.KeePassXc.Add("rdp://127.0.0.3", "admin", "pw-2", "管理者");

            await app.SelectInListAsync(_a);
            await Keyboard.PressAsync(Keys.Enter);
            var choose = await Howdy.FormOf<KeePassXcChooseForm>();
            await choose.All<ListView>().Single().SelectAsync("管理者");
            await choose.All<CheckBox>().Single().ToggleAsync();
            Desktop.Shot("KeePassXC-選ぶ");
            await choose.PressAndCloseAsync("接続");
            await StartedAsync(app, _a);
            Assert.Equal("admin", app.SessionOf(_a)!.Get<string>("_logonUserName"));
            Assert.Equal("", app.Hosts.Find(_a.Id)!.UserName);
            app.Windows.CloseAll();

            await StartAsync(app, _a);
            Assert.Equal("admin", app.SessionOf(_a)!.Get<string>("_logonUserName"));

            // 接続ログに、KeePassXC のユーザー名とパスワードは入らない
            var log = string.Join("\n", Directory.GetFiles(dir.Paths.LogsDirectory).Select(File.ReadAllText));
            Assert.Contains("KeePassXc", log);
            Assert.DoesNotContain("admin", log);
            Assert.DoesNotContain("pw-2", log);
        }, Seed);
    }

    /// <summary>KeePassXC が動いていなければ、どうすればよいかを出す。</summary>
    [UiFact]
    public void NotRunning_TellsWhatToDo()
    {
        _a.OwnSource = CredentialSourceKind.KeePassXc;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.SelectInListAsync(_a);
            await Keyboard.PressAsync(Keys.Enter);
            Assert.Contains("ブラウザー統合を有効にする", await Howdy.Answer(ok: true));
            Assert.Null(app.SessionOf(_a));
        }, Seed);
    }

    /// <summary>関連付けは、そのままでは読めない形でファイルに入る。別の PC から持ってきたものなど、読めないときは空。</summary>
    [Fact]
    public void Links_AreSealedForThisUser()
    {
        using var dir = new TempDir();
        using (var hosts = new HostRepository(dir.Paths))
        {
            var links = new KeePassXcLinks(hosts);
            Assert.Empty(links.Load());
            links.Save([new KeePassXcAssociation("howdy", "secret-key"), new KeePassXcAssociation("別", "key-2")]);
        }

        using var again = new HostRepository(dir.Paths);
        Assert.Equal([new KeePassXcAssociation("howdy", "secret-key"), new KeePassXcAssociation("別", "key-2")], new KeePassXcLinks(again).Load());
        Assert.DoesNotContain("secret-key", File.ReadAllText(dir.Paths.HostsFile));
        Assert.DoesNotContain("secret-key", Encoding.UTF8.GetString(again.KeePassXcLink!));

        var changed = (byte[])again.KeePassXcLink!.Clone();
        changed[^1] ^= 1;
        again.SetKeePassXcLink(changed);
        Assert.Empty(new KeePassXcLinks(again).Load());
    }

    private static string SourceText(Howdy app) => app.Main.All<HostDetailPanel>().Single().Detail!.SourceName;

    private static void Choose(Form form, string text)
    {
        var box = form.All<CredentialSourceBox>().Single();
        box.SelectedItem = box.Items.Cast<object>().Single(i => i.ToString() == text);
    }

    private static async Task SwitchAsync(Howdy app, string choice)
    {
        var form = await app.OpenSettingsAsync("接続");
        await form.All<RadioButton>().Single(r => r.Text == choice).ToggleAsync();
        Desktop.Shot("KeePassXC-設定");
        await form.PressAndCloseAsync("保存");
    }

    private static async Task<string> AnswerAdviceAsync(bool yes)
    {
        await Howdy.Until(() => Desktop.Dialogs().Count > 0, "ロックをすすめる画面が出た状態");
        await Task.Delay(200);
        var dialog = Desktop.Dialogs()[0];
        var text = Desktop.TextOf(dialog);
        Desktop.Shot("KeePassXC-ロックをすすめる");
        Desktop.Press(dialog, yes ? 6 : 7); // IDYES / IDNO
        await Howdy.Until(() => !Desktop.Exists(dialog), "閉じた状態");
        return text;
    }

    /// <summary>接続を始めて、ホスト一覧の後始末 (最終接続など) まで終わるのを待つ。</summary>
    private static Task StartedAsync(Howdy app, HostEntry host) =>
        Howdy.Until(() => app.SessionOf(host) is { IsActive: true } && !app.Main.Get<bool>("_busy"), $"{host.Title} への接続を始めた状態");

    private static async Task StartAsync(Howdy app, HostEntry host)
    {
        await app.SelectInListAsync(host);
        await Keyboard.PressAsync(Keys.Enter);
        await StartedAsync(app, host);
    }
}

/// <summary>本物の KeePassXC を使うテスト。GitHub Actions の keepassxc の分だけで動かす (KeePassXC を用意してあるところ)。</summary>
public sealed class KeePassXcFactAttribute : FactAttribute
{
    public KeePassXcFactAttribute()
    {
        if (RealKeePassXc.Folder.Length == 0)
        {
            Skip = "KeePassXC が用意されていません (GitHub Actions でだけ動かします)。";
        }
    }
}

public class RealKeePassXcTests
{
    /// <summary>
    /// 本物の KeePassXC から取り出したユーザー名とパスワードで、本物の RDP の接続先にログオンする。
    /// ロックの解除 → 関連付け → 許可 と進み、次からは許可だけ。
    /// </summary>
    [KeePassXcFact]
    public void Connects_WithTheEntryInKeePassXc()
    {
        var host = Target.Host(1);
        var (user, address) = (host.UserName, host.HostName);
        host.UserName = "";
        host.OwnSource = CredentialSourceKind.KeePassXc;
        RemoteSide.SignOut(user);
        using var dir = new TempDir();
        using var keePassXc = RealKeePassXc.Start(dir.Path, $"rdp://{address}", user, Target.Password);
        Howdy.Run(dir, async app =>
        {
            await app.SelectInListAsync(host);
            await Keyboard.PressAsync(Keys.Enter);

            // 1. ロックの解除 (howdy-rdp の頼みで、KeePassXC の解除の画面が前に出る)
            await Howdy.FormOf<KeePassXcWaitForm>();
            await keePassXc.UnlockAsync();

            // 2. 関連付け
            await keePassXc.FrontAsync("KeePassXC - New key association request");
            Desktop.Shot("本物の KeePassXC-関連付け");
            await Keyboard.TypeAsync("howdy-rdp");
            await Keyboard.PressAsync(Keys.Enter);

            // 3. 許可
            await keePassXc.FrontAsync("KeePassXC - Browser Access Request");
            Desktop.Shot("本物の KeePassXC-許可");
            await Keyboard.PressAsync(Keys.Enter);
            var session = await app.ConnectedAsync(host);
            Assert.Equal(user, session.Get<string>("_logonUserName"));
            Assert.Equal("", session.Host.UserName);
            Assert.Empty(Application.OpenForms.OfType<KeePassXcWaitForm>());
            Assert.Equal(0, app.Keys.AskedCount);
            app.Windows.CloseAll();

            // 次からは、許可だけ
            await app.SelectInListAsync(host);
            await Keyboard.PressAsync(Keys.Enter);
            await keePassXc.FrontAsync("KeePassXC - Browser Access Request");
            await Keyboard.PressAsync(Keys.Escape);
            await Howdy.Until(() => app.Main.Get<ToolStripStatusLabel>("_status").Text!.Contains("許可されなかった"), "断られたと出た状態", 20);
            Assert.Null(app.SessionOf(host));
        }, hosts => hosts.Upsert(host), realKeePassXc: true);
    }
}

/// <summary>テスト用のデータベースを開いた、本物の KeePassXC。</summary>
internal sealed class RealKeePassXc : IDisposable
{
    private const string Master = "test-master-password";
    private readonly Process _process;

    private RealKeePassXc(Process process)
    {
        _process = process;
    }

    public static string Folder { get; } = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_KEEPASSXC") ?? "";

    /// <summary>エントリを 1 つ入れたデータベースを作り、ロックしたままの KeePassXC を起動する。</summary>
    public static RealKeePassXc Start(string folder, string url, string user, string password)
    {
        string Id() => Convert.ToBase64String(Guid.NewGuid().ToByteArray());
        string Field(string key, string value) => $"<String><Key>{key}</Key><Value>{System.Security.SecurityElement.Escape(value)}</Value></String>";
        var xml = Path.Combine(folder, "test.xml");
        var database = Path.Combine(folder, "test.kdbx");
        File.WriteAllText(
            xml,
            "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><KeePassFile><Meta><Generator>test</Generator><DatabaseName>test</DatabaseName></Meta><Root><Group>" +
            $"<UUID>{Id()}</UUID><Name>Root</Name><Entry><UUID>{Id()}</UUID>{Field("Title", "server")}{Field("UserName", user)}{Field("Password", password)}{Field("URL", url)}</Entry>" +
            "</Group></Root></KeePassFile>",
            new UTF8Encoding(false));
        using (var cli = Process.Start(new ProcessStartInfo(Path.Combine(Folder, "keepassxc-cli.exe"), ["import", "--set-password", xml, database]) { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true })!)
        {
            cli.StandardInput.WriteLine(Master);
            cli.StandardInput.WriteLine(Master);
            cli.StandardInput.Close();
            Assert.True(cli.WaitForExit(60_000));
        }

        File.Delete(xml);
        Assert.True(File.Exists(database));
        var config = Path.Combine(folder, "keepassxc.ini");
        File.WriteAllText(config, """
            [General]
            UpdateCheckMessageShown=true
            SingleInstance=false
            [GUI]
            Language=en_US
            CheckForUpdates=false
            [Browser]
            Enabled=true
            UpdateBinaryPath=false
            """);
        var process = Process.Start(new ProcessStartInfo(
            Path.Combine(Folder, "KeePassXC.exe"),
            ["--config", config, "--localconfig", Path.Combine(folder, "keepassxc.local.ini"), database]) { UseShellExecute = false })!;
        var until = DateTime.UtcNow.AddSeconds(40);
        while (!Directory.GetFiles(@"\\.\pipe\").Any(p => p.Contains("KeePassXC.BrowserServer", StringComparison.OrdinalIgnoreCase)) || process.MainWindowHandle == IntPtr.Zero)
        {
            Assert.False(process.HasExited, "KeePassXC がすぐ終わりました。");
            Assert.True(DateTime.UtcNow < until, "KeePassXC の準備が終わりません。");
            Thread.Sleep(200);
            process.Refresh();
        }

        Thread.Sleep(1500);
        return new RealKeePassXc(process);
    }

    /// <summary>マスターパスワードを入れて、ロックを解除する。</summary>
    public async Task UnlockAsync()
    {
        await Task.Delay(1000);
        _process.Refresh();
        TestLog.Write($"解除を頼んだあとに前にある窓: {Desktop.Describe(Desktop.Foreground)}");
        Desktop.Shot("本物の KeePassXC-ロックの解除");
        await FrontAsync(IsOwn(Desktop.Foreground) ? Desktop.Foreground : _process.MainWindowHandle);
        await Keyboard.TypeAsync(Master);
        await Keyboard.PressAsync(Keys.Enter);
    }

    /// <summary>その題名の画面が出るのを待ち、前に出す。</summary>
    public async Task FrontAsync(string title)
    {
        var found = IntPtr.Zero;
        await Howdy.Until(() => (found = FindWindow(null, title)) != IntPtr.Zero && IsWindowVisible(found), $"KeePassXC の「{title}」が出た状態", 30);
        await Task.Delay(500);
        TestLog.Write($"「{title}」が出たときに前にある窓: {Desktop.Describe(Desktop.Foreground)}");
        await FrontAsync(found);
    }

    private static async Task FrontAsync(IntPtr window)
    {
        if (Desktop.Foreground != window)
        {
            Desktop.Front(window);
            await Howdy.Until(() => Desktop.Foreground == window, "KeePassXC の画面が前に出た状態");
        }

        await Task.Delay(300);
    }

    private bool IsOwn(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out var id);
        return id == (uint)_process.Id;
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")]
    private static extern IntPtr FindWindow(string? className, string title);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
