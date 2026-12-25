using System.Runtime.InteropServices;
using HowdyRdp.App.Forms;
using HowdyRdp.Core.Commands;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>コマンド入力欄とショートカットを、本物のキーで。どれが候補になるかの決まりは Core の CommandEngineTests。</summary>
public class CommandBarTests
{
    private static readonly Keys[] DefaultKey = [Keys.ControlKey, Keys.Menu, Keys.G];
    private readonly HostEntry _jump = new() { DisplayName = "jump01", HostName = "jump01.example.invalid", UserName = "takumi" };
    private readonly HostEntry _web1 = new() { DisplayName = "web01", HostName = "web01.example.invalid", UserName = "takumi" };
    private readonly HostEntry _web2 = new() { DisplayName = "web02", HostName = "web02.example.invalid", UserName = "takumi" };

    private void Seed(HostRepository hosts)
    {
        hosts.Upsert(_jump);
        hosts.Upsert(_web1);
        hosts.Upsert(_web2);
    }

    [UiFact]
    public void Shortcut_OpensTheBar_OverAnotherApp_AndEscGoesBackToIt()
    {
        using var dir = new TempDir();
        using var other = new OtherApp();
        Howdy.Run(dir, async app =>
        {
            var before = await other.FrontAsync();
            await Keyboard.PressAsync(DefaultKey);
            var bar = await app.CommandBarAsync();
            Desktop.Shot("コマンド-ほかのアプリの上");
            Assert.True(bar.TopMost);

            // Esc で閉じて、使っていたアプリに戻る
            await Keyboard.PressAsync(Keys.Escape);
            await Howdy.Until(() => app.CommandBar is null, "入力欄が閉じた状態");
            await Howdy.Until(() => Desktop.Foreground == before, () => $"元のアプリが前に戻った状態 (今は {Desktop.Describe(Desktop.Foreground)})");

            // 出ているときにもう一度押すと閉じる
            await Keyboard.PressAsync(DefaultKey);
            await app.CommandBarAsync();
            await Keyboard.PressAsync(DefaultKey);
            await Howdy.Until(() => app.CommandBar is null, "もう一度押して閉じた状態");

            // ほかの窓を押しても閉じる
            await Keyboard.PressAsync(DefaultKey);
            await app.CommandBarAsync();
            await other.FrontAsync();
            await Howdy.Until(() => app.CommandBar is null, "ほかの窓に移って閉じた状態");
        }, Seed);
    }

    [UiFact]
    public void TypingTabAndEnter_AsksHelloInFront_ThenConnects()
    {
        using var silent = new SilentServer();
        _jump.HostName = "127.0.0.3";
        _jump.Port = silent.Port;
        using var dir = new TempDir();
        using var other = new OtherApp();
        Howdy.Run(dir, async app =>
        {
            // Hello の画面が出るところで、howdy-rdp が前にいる (後ろに隠れると、Hello に気づけない)
            var front = "";
            var asked = app.Keys.AskedCount;
            app.Keys.Asked = () => front = Desktop.Foreground == app.Main.Handle ? "howdy-rdp" : Desktop.Describe(Desktop.Foreground);

            // 途中でキャンセルすると、つながない
            await other.FrontAsync();
            app.Keys.CancelNext();
            await Keyboard.PressAsync(DefaultKey);
            await app.CommandBarAsync();
            await Keyboard.TypeAsync("connect jump01");
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => app.Keys.AskedCount == asked + 1, "Hello を聞いた状態");
            await Task.Delay(500);
            Assert.Equal("howdy-rdp", front);
            Assert.Empty(app.Windows.Sessions);

            // Tab で名前を補い、Enter でつなぐ
            front = "";
            await other.FrontAsync();
            await Keyboard.PressAsync(DefaultKey);
            var bar = await app.CommandBarAsync();
            await Keyboard.TypeAsync("connect ju");
            await Keyboard.PressAsync(Keys.Tab);
            Assert.Equal("connect jump01", bar.Get<TextBox>("_input").Text);
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => app.SessionOf(_jump) is { IsActive: true }, "jump01 への接続を始めた状態");
            Assert.Equal(asked + 2, app.Keys.AskedCount);
            Assert.Equal("howdy-rdp", front);
            Assert.Null(app.CommandBar);
        }, Seed, new Dictionary<Guid, string> { [_jump.Id] = "not-used" });
    }

    /// <summary>/admin を付けると、管理用セッションでつなぐ設定が RDP コントロールに渡る。</summary>
    [UiFact]
    public void TypingAdmin_ConnectsToTheAdminSession()
    {
        using var silent = new SilentServer();
        _jump.HostName = "127.0.0.3";
        _jump.Port = silent.Port;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.ClickToolAsync("コマンド");
            var bar = await app.CommandBarAsync();
            await Keyboard.TypeAsync("connect jump01 /");
            Desktop.Shot("コマンド-admin を補う");
            await Keyboard.PressAsync(Keys.Tab);
            Assert.Equal("connect jump01 /admin", bar.Get<TextBox>("_input").Text);
            Desktop.Shot("コマンド-admin");
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => app.SessionOf(_jump) is { IsActive: true }, "jump01 への接続を始めた状態");
            var session = app.SessionOf(_jump)!;
            Assert.True(session.IsAdmin);
            Assert.True(SessionWindowTests.Flag(session.Get<object>("_rdp"), "AdvancedSettings9", "ConnectToAdministerServer"));
            Assert.Equal("jump01 (管理用)", Assert.IsType<TabPage>(session.Parent).Text);
        }, Seed, new Dictionary<Guid, string> { [_jump.Id] = "not-used" });
    }

    [UiFact]
    public void Wildcard_ListsTargets_AndDeleteLeavesOneOut()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.ClickToolAsync("コマンド");
            var bar = await app.CommandBarAsync();
            await Keyboard.TypeAsync("connect web*");
            Assert.Equal([_web1.Id, _web2.Id], TargetsOf(bar));
            Desktop.Shot("コマンド-まとめて");

            // ↓ で 2 台目を選び、Delete で外す。もう一度で戻る
            await Keyboard.PressAsync(Keys.Down);
            await Keyboard.PressAsync(Keys.Delete);
            Assert.Equal([_web1.Id], TargetsOf(bar));
            await Keyboard.PressAsync(Keys.Delete);
            Assert.Equal([_web1.Id, _web2.Id], TargetsOf(bar));

            // 行を押しても外せる
            var row = new Point(bar.Width / 2, bar.Get<int>("RowsTop") + (bar.Get<int>("RowHeight") / 2));
            await Desktop.ClickAsync(bar, row);
            Assert.Equal([_web2.Id], TargetsOf(bar));
            await Keyboard.PressAsync(Keys.Escape);
        }, Seed);
    }

    [UiFact]
    public void ShortcutBox_TakesTheKeysPressed_EvenWithWin_AndTheNewKeyWorks()
    {
        using var dir = new TempDir();
        using var other = new OtherApp();
        Howdy.Run(dir, async app =>
        {
            var (form, box) = await OpenCommandPageAsync(app);

            // 使えない組み合わせは入らない
            await Desktop.ClickAsync(box);
            await Keyboard.PressAsync(Keys.ControlKey, Keys.C);
            Assert.Equal("Ctrl+Alt+G", box.Text);

            // Win キーとの組み合わせも、押したとおりに入る
            await Keyboard.PressAsync(Keys.LWin, Keys.ShiftKey, Keys.I);
            Assert.Equal("Win+Shift+I", box.Text);
            await Keyboard.PressAsync(Keys.LWin, Keys.ControlKey, Keys.J);
            Assert.Equal("Win+Ctrl+J", box.Text);
            Desktop.Shot("設定-ショートカット");
            await SaveAsync(form);
            Assert.Equal("Win+Ctrl+J", app.Settings.Current.CommandKeyInUse);

            // 前のキーでは出ず、新しいキーで出る
            await other.FrontAsync();
            await Keyboard.PressAsync(DefaultKey);
            await Task.Delay(700);
            Assert.Null(app.CommandBar);
            await Keyboard.PressAsync(Keys.LWin, Keys.ControlKey, Keys.J);
            await app.CommandBarAsync();
            await Keyboard.PressAsync(Keys.Escape);
            await Howdy.Until(() => app.CommandBar is null, "入力欄が閉じた状態");

            // チェックを外すと、どのキーでも出ない
            (form, _) = await OpenCommandPageAsync(app);
            await Desktop.ClickAsync(form.All<CheckBox>().Single(c => c.Text.StartsWith("ショートカットで", StringComparison.Ordinal)));
            await SaveAsync(form);
            await other.FrontAsync();
            await Keyboard.PressAsync(Keys.LWin, Keys.ControlKey, Keys.J);
            await Task.Delay(700);
            Assert.Null(app.CommandBar);
        }, Seed);

        // 起動し直しても、オフのまま
        Howdy.Run(dir, async app =>
        {
            Assert.Equal("", app.Settings.Current.CommandKeyInUse);
            await other.FrontAsync();
            await Keyboard.PressAsync(DefaultKey);
            await Keyboard.PressAsync(Keys.LWin, Keys.ControlKey, Keys.J);
            await Task.Delay(700);
            Assert.Null(app.CommandBar);
        });
    }

    [UiFact]
    public void ShortcutTakenByAnotherApp_IsToldWhenSaving()
    {
        using var dir = new TempDir();
        using var taken = new TakenHotKey(Keys.K);
        Howdy.Run(dir, async app =>
        {
            var (form, box) = await OpenCommandPageAsync(app);
            await Desktop.ClickAsync(box);
            box.Value = HotKey.TryParse("Ctrl+Alt+K", out var key) ? key : throw new InvalidOperationException();
            await Desktop.ClickAsync(form.All<Button>().Single(b => b.DialogResult == DialogResult.OK));
            Assert.Contains("ショートカット Ctrl+Alt+K は、ほかのアプリが使っています。", await Howdy.Answer(ok: true));

            // 画面は閉じず、保存もしていない
            Assert.True(form.Visible);
            await Desktop.ClickAsync(form.All<Button>().Single(b => b.DialogResult == DialogResult.Cancel));
            Assert.Equal("Ctrl+Alt+G", app.Settings.Current.CommandKeyInUse);
        }, Seed);
    }

    private static IEnumerable<Guid> TargetsOf(CommandBarForm bar) =>
        bar.Get<CommandView>("_view").Action?.Targets.Select(t => t.HostId) ?? [];

    private static async Task<(SettingsForm Form, HotKeyBox Box)> OpenCommandPageAsync(Howdy app)
    {
        var form = await app.OpenSettingsAsync("コマンド");
        return (form, form.All<HotKeyBox>().Single());
    }

    private static async Task SaveAsync(SettingsForm form)
    {
        await Desktop.ClickAsync(form.All<Button>().Single(b => b.DialogResult == DialogResult.OK));
        await Howdy.Until(() => form.IsDisposed || !form.Visible, "設定の画面が閉じた状態");
    }

    /// <summary>ほかのアプリが Ctrl + Alt + キー を先に使っている状態 (別のスレッドで登録する)。</summary>
    private sealed class TakenHotKey : IDisposable
    {
        private readonly ManualResetEventSlim _stop = new();
        private readonly Thread _thread;

        public TakenHotKey(Keys key)
        {
            using var ready = new ManualResetEventSlim();
            var registered = false;
            _thread = new Thread(() =>
            {
                registered = RegisterHotKey(IntPtr.Zero, 1, 0x0001 | 0x0002, (uint)key);
                ready.Set();
                _stop.Wait();
                UnregisterHotKey(IntPtr.Zero, 1);
            });
            _thread.Start();
            ready.Wait();
            Assert.True(registered);
        }

        public void Dispose()
        {
            _stop.Set();
            _thread.Join();
            _stop.Dispose();
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
