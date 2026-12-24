using HowdyRdp.App.Forms;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>設定・接続ログ・バックアップ・起動時のロックの画面。中の決まり (暗号化、絞り込みなど) は Core のテスト。</summary>
public class SettingsTests
{
    private const string Secret = "Zz9-test-only-password";
    private readonly HostEntry _a = new() { DisplayName = "server-a", HostName = "127.0.0.3", UserName = "takumi" };
    private readonly HostEntry _b = new() { DisplayName = "server-b", HostName = "127.0.0.3", UserName = "sakura" };

    private void Seed(HostRepository hosts)
    {
        hosts.Upsert(_a);
        hosts.Upsert(_b);
    }

    private Dictionary<Guid, string> Passwords => new() { [_a.Id] = Secret, [_b.Id] = Secret };

    [UiFact]
    public void HelloSkipMinutes_AskOnceInsteadOfEveryTime()
    {
        using var silent = new SilentServer();
        _a.Port = _b.Port = silent.Port;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            // 既定は接続のたびに聞く
            Assert.Equal("本人確認: 接続のたびに", app.Main.Get<ToolStripStatusLabel>("_helloChip").Text);
            var asked = app.Keys.AskedCount;
            await StartAsync(app, _a);
            await StartAsync(app, _b);
            Assert.Equal(asked + 2, app.Keys.AskedCount);
            app.Windows.CloseAll();

            // 「一度確認したら 5 分は省略する」にすると、2 台目では聞かない
            var form = await app.OpenSettingsAsync("全般");
            var every = form.All<RadioButton>().Single(r => r.Text == "接続のたびに確認する");
            var skip = form.All<RadioButton>().Single(r => r.Text == "一度確認したら");
            Assert.True(every.Checked);
            await skip.ToggleAsync();
            Assert.True(skip.Checked);
            Assert.False(every.Checked);
            Desktop.Shot("設定-全般");
            await form.PressAndCloseAsync("保存");
            Assert.Equal("本人確認: 5 分は省略", app.Main.Get<ToolStripStatusLabel>("_helloChip").Text);
            asked = app.Keys.AskedCount;
            await StartAsync(app, _a);
            await StartAsync(app, _b);
            Assert.Equal(asked + 1, app.Keys.AskedCount);

            // PC をロックすると、省略は解ける
            app.Windows.CloseAll();
            await StartAsync(app, _a);
            Assert.Equal(asked + 1, app.Keys.AskedCount);
            app.Windows.CloseAll();
            Desktop.TellPcLocked();
            await Task.Delay(500);
            await StartAsync(app, _a);
            Assert.Equal(asked + 2, app.Keys.AskedCount);
            app.Windows.CloseAll();

            // キャンセルした設定は残らない
            form = await app.OpenSettingsAsync("全般");
            every = form.All<RadioButton>().Single(r => r.Text == "接続のたびに確認する");
            await every.ToggleAsync();
            Assert.True(every.Checked);
            await form.PressAndCloseAsync("キャンセル");
            Assert.Equal(5, app.Settings.Current.HelloSkipMinutes);
        }, Seed, Passwords);
    }

    [UiFact]
    public void Glass_IsBandsAtFirst_AndTheChoiceIsRememberedAfterRestart()
    {
        using var dir = new TempDir();
        const string off = "使わない (いつもの見た目)";
        static GlassBands Glass(Howdy app) => app.Main.Get<GlassBands>("_glass");
        static RadioButton Choice(Form form, string text) => form.All<RadioButton>().Single(r => r.Text == text);
        Howdy.Run(dir, async app =>
        {
            Assert.Equal(GlassMode.Bands, Glass(app).Mode);
            Assert.True(Glass(app).Active);
            var form = await app.OpenSettingsAsync("見た目");
            Assert.True(Choice(form, "上と下の帯").Checked);
            Desktop.Shot("設定-見た目");

            // キャンセルなら変わらない
            await Choice(form, off).ToggleAsync();
            await form.PressAndCloseAsync("キャンセル");
            Assert.Equal(GlassMode.Bands, Glass(app).Mode);

            // 保存すると、その場で変わる
            form = await app.OpenSettingsAsync("見た目");
            await Choice(form, off).ToggleAsync();
            await form.PressAndCloseAsync("保存");
            Assert.Equal(GlassMode.Off, Glass(app).Mode);
            Assert.False(Glass(app).Active);
            form = await app.OpenSettingsAsync("見た目");
            await Choice(form, "上と下の帯").ToggleAsync();
            await form.PressAndCloseAsync("保存");
            Assert.Equal(GlassMode.Bands, Glass(app).Mode);
            Assert.True(Glass(app).Active);
            form = await app.OpenSettingsAsync("見た目");
            await Choice(form, off).ToggleAsync();
            await form.PressAndCloseAsync("保存");
        }, Seed);

        // 次に起動したときも同じ
        Howdy.Run(dir, app =>
        {
            Assert.Equal(GlassMode.Off, Glass(app).Mode);
            Assert.False(Glass(app).Active);
            return Task.CompletedTask;
        });
    }

    [UiFact]
    public void ResettingTheKey_AsksFirst_ThenForgetsThePasswords()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await (await app.OpenSettingsAsync("全般")).PressAndCloseAsync("鍵を作り直す…");
            Assert.Contains("内蔵に保存したパスワード (2 件) はすべて消え", await Howdy.Answer(ok: false));
            Assert.Equal(2, app.Vault.Count);
            await (await app.OpenSettingsAsync("全般")).PressAndCloseAsync("鍵を作り直す…");
            await Howdy.Answer(ok: true);
            await Howdy.Until(() => app.Vault.Count == 0, "内蔵が空になった状態");
            Assert.Equal(2, app.Hosts.All.Count);
        }, Seed, Passwords);
    }

    [UiFact]
    public void ConnectionLog_IsWritten_ShownFilteredAndCopied_AndCanBeTurnedOff()
    {
        using var silent = new SilentServer();
        _a.Port = _b.Port = silent.Port;
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            // ファイル名の書式を変える
            var form = await app.OpenSettingsAsync("ログ");
            var format = form.All<ComboBox>().Single(c => c.Items.Contains("connections-%Y-%m-%d.jsonl"));
            format.SelectedItem = "connections-%Y-%m-%d.jsonl";
            await form.PressAndCloseAsync("保存");
            await StartAsync(app, _a);
            await StartAsync(app, _b);
            app.Windows.CloseAll();
            var file = Path.Combine(dir.Paths.LogsDirectory, $"connections-{DateTime.Now:yyyy-MM-dd}.jsonl");
            await Howdy.Until(() => File.Exists(file), $"{file} ができた状態");
            HostListTests.AssertNotOnDisk(dir, Secret);

            // ログビューアーに出る。文字で絞り込める
            await app.ClickToolAsync("ログ");
            var viewer = await Howdy.FormOf<LogViewerForm>();
            var list = viewer.All<ListView>().Single(l => l.VirtualMode);
            var all = list.VirtualListSize;
            Assert.True(all >= 2, $"ログは {all} 件でした。");
            Assert.Contains(Enumerable.Range(0, all), i => Row(list, i).Contains("接続開始"));
            await viewer.All<TextBox>().Single(t => t.PlaceholderText.StartsWith("検索する文字", StringComparison.Ordinal)).RetypeAsync("server-b");
            await Howdy.Until(() => list.VirtualListSize < all, "絞り込んだ状態");
            Assert.True(list.VirtualListSize > 0);
            Assert.All(Enumerable.Range(0, list.VirtualListSize), i => Assert.Contains("server-b", Row(list, i)));
            Desktop.Shot("ログ-絞り込み");
            var rows = list.ClientSize.Height / list.GetItemRect(0).Height;
            Assert.True(rows >= 6, $"一覧には見出しを入れて {rows} 行ぶんしか見えません ({list.ClientSize.Height} px)。");

            // 選んだ行の中身が下に出て、生ログをコピーできる
            var rect = list.GetItemRect(0);
            await Desktop.ClickAsync(list, new Point(rect.Left + 40, rect.Top + (rect.Height / 2)));
            var detail = viewer.All<ListView>().Single(l => !l.VirtualMode);
            Assert.Contains(detail.Items.Cast<ListViewItem>(), i => i.SubItems[1].Text.Contains("sakura", StringComparison.Ordinal));
            await viewer.PressAsync("この行の生ログをコピー");
            Assert.Contains($"\"hostId\":\"{_b.Id:D}\"", Clipboard.GetText().Replace(" ", "", StringComparison.Ordinal));

            // 出ている行だけを、テキストで保存して開く
            var text = Path.Combine(dir.Path, "shown.txt");
            var notepads = System.Diagnostics.Process.GetProcessesByName("notepad").Select(p => p.Id).ToHashSet();
            await viewer.PressAsync("表示中の行をテキストで保存して開く…");
            await FormDriver.PickFileAsync("表示中の行を保存", text);
            await Howdy.Until(() => File.Exists(text) && System.Diagnostics.Process.GetProcessesByName("notepad").Any(p => !notepads.Contains(p.Id)), "保存して、メモ帳で開いた状態", 20);
            Assert.Equal(list.VirtualListSize, File.ReadAllLines(text).Count(l => l.Contains(_b.Id.ToString("D"), StringComparison.Ordinal)));
            foreach (var notepad in System.Diagnostics.Process.GetProcessesByName("notepad").Where(p => !notepads.Contains(p.Id)))
            {
                notepad.Kill();
            }

            await viewer.PressAsync("条件を消す");
            Assert.Equal(all, list.VirtualListSize);
            await viewer.PressAndCloseAsync("閉じる");

            // オフにすると、書かない
            form = await app.OpenSettingsAsync("ログ");
            await form.All<CheckBox>().Single(c => c.Text == "接続ログを自動で取る").ToggleAsync();
            await form.PressAndCloseAsync("保存");
            var length = new FileInfo(file).Length;
            await StartAsync(app, _a);
            app.Windows.CloseAll();
            await Task.Delay(500);
            Assert.Equal(length, new FileInfo(file).Length);
        }, Seed, Passwords);
    }

    [UiFact]
    public void Backup_WithPassphrase_BringsHostsAndPasswordsToAnotherPc()
    {
        using var files = new TempDir();
        var file = Path.Combine(files.Path, "backup.json");
        var passphrase = "";
        using (var dir = new TempDir())
        {
            Howdy.Run(dir, async app =>
            {
                await OpenBackupMenuAsync(app, "エクスポート…");
                var form = await Howdy.FormOf<ExportForm>();
                await form.All<RadioButton>().Single(r => r.Text.StartsWith("パスフレーズで暗号化する", StringComparison.Ordinal)).ToggleAsync();

                // 短いパスフレーズは断る
                await form.Get<TextBox>("_pass1").RetypeAsync("short");
                await form.Get<TextBox>("_pass2").RetypeAsync("short");
                await form.PressAsync("エクスポート…");
                Assert.Contains("文字以上にしてください", await Howdy.Answer(ok: true));
                Assert.True(form.Visible);

                // 「自動で作る」で作り、保存先を選ぶ。パスワードが入ることを確かめてから、Hello を聞く
                await form.PressAsync("自動で作る");
                Assert.Contains("置き換えますか?", await Howdy.Answer(ok: true));
                await Howdy.Until(() => form.Get<TextBox>("_pass1").TextLength >= 32, "パスフレーズができた状態");
                passphrase = form.Get<TextBox>("_pass1").Text;
                Assert.Equal(passphrase, form.Get<TextBox>("_pass2").Text);
                Desktop.Shot("バックアップ-エクスポート");
                await form.PressAsync("エクスポート…");
                await FormDriver.PickFileAsync("エクスポート先", file);
                var asked = app.Keys.AskedCount;
                Assert.Contains("パスワード (2 件) の中身を、パスフレーズで暗号化したファイルに入れます。", await Howdy.Answer(ok: true));
                Assert.Contains(file, await Howdy.Answer(ok: true, seconds: 30));
                Assert.Equal(asked + 1, app.Keys.AskedCount); // 2 件でも、聞くのは 1 回
            }, Seed, Passwords);
        }

        HostListTests.AssertNotOnDisk(files, Secret);
        HostListTests.AssertNotOnDisk(files, "server-a");

        // 別の PC (設定も鍵も空) で戻す
        using var other = new TempDir();
        Howdy.Run(other, async app =>
        {
            // パスフレーズが違えば、何も戻さない
            await OpenBackupMenuAsync(app, "インポート…");
            await FormDriver.PickFileAsync("インポートするファイル", file);
            await EnterPassphraseAsync(new string('x', 40));
            Assert.Contains("ファイルを開けませんでした。", await Howdy.Answer(ok: true, seconds: 30));
            Assert.Empty(app.Hosts.All);

            await OpenBackupMenuAsync(app, "インポート…");
            await FormDriver.PickFileAsync("インポートするファイル", file);
            await EnterPassphraseAsync(passphrase);
            var form = await Howdy.FormOf<ImportForm>();
            Desktop.Shot("バックアップ-インポート");
            Assert.Contains(form.All<Label>(), l => l.Text.Contains("ホスト 2 件、グループ 0 件、パスワード 2 件、設定", StringComparison.Ordinal));
            await form.PressAsync("戻す");
            var done = await Howdy.Answer(ok: true, seconds: 30);
            Assert.Contains("ホストを 2 件追加", done);
            Assert.Contains("パスワードを 2 件戻しました。", done);
            Assert.Equal(["server-a", "server-b"], app.Hosts.All.Select(h => h.Title).Order());
            foreach (var host in app.Hosts.All)
            {
                Assert.Equal(Secret, await app.Vault.GetPasswordAsync(host.Id));
            }
        });
    }

    [UiFact]
    public void StartupLock_EncryptsTheList_AndOpensWithMasterPasswordOrHello()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            Assert.Contains("server-a", File.ReadAllText(dir.Paths.HostsFile));

            // Hello とマスターパスワードの両方で開けるようにする
            await (await app.OpenSettingsAsync("全般")).PressAndCloseAsync("起動時のロック…");
            var form = await Howdy.FormOf<LockForm>();
            await form.All<RadioButton>().Single(r => r.Text.StartsWith("Windows Hello でも、マスターパスワードでも", StringComparison.Ordinal)).ToggleAsync();
            await form.PressAsync("自動で作る");
            var master = form.Get<TextBox>("_pass1").Text;
            Assert.True(master.Length >= 32);
            Desktop.Shot("ロック-決める");
            await form.PressAndCloseAsync("OK");
            Assert.Contains("今、バックアップ (エクスポート) を取りますか?", await Howdy.Answer(ok: false, seconds: 30));
            Assert.Equal("起動時のロック: Hello かマスターパスワード", app.Main.Get<ToolStripStatusLabel>("_lockChip").Text);
            HostListTests.AssertNotOnDisk(dir, "server-a");
            HostListTests.AssertNotOnDisk(dir, master);

            // 起動したときに出る画面。違うマスターパスワードでは開かない
            using (var unlock = Unlock(app, dir, out var opened))
            {
                await Howdy.Until(() => unlock.Visible, "ロックの画面が出た状態");
                var password = unlock.Get<TextBox>("_password");
                await password.RetypeAsync("wrong");
                await Keyboard.PressAsync(Keys.Enter);
                await Howdy.Until(() => unlock.Get<Label>("_error").Text.Length > 0, "わけが出た状態", 20);
                Desktop.Shot("ロック-違うパスワード");
                Assert.False(opened.Task.IsCompleted);
                Assert.Null(unlock.Repository);

                await password.RetypeAsync(master);
                await Keyboard.PressAsync(Keys.Enter);
                await AssertOpenedAsync(unlock, opened);
            }

            // Hello でも開く。Hello は、ボタンを押すまで聞かない
            var keys = (TestKeys)app.LockKeys;
            var asked = keys.AskedCount;
            using (var unlock = Unlock(app, dir, out var opened))
            {
                await Howdy.Until(() => unlock.Visible, "ロックの画面が出た状態");
                Assert.False(unlock.Get<CheckBox>("_preferHello").Checked);
                await Task.Delay(500);
                Assert.Equal(asked, keys.AskedCount);
                await unlock.PressAsync("Windows Hello");
                await AssertOpenedAsync(unlock, opened);
                Assert.Equal(asked + 1, keys.AskedCount);
            }

            // ロックを外すと、読めるファイルに戻る
            await (await app.OpenSettingsAsync("全般")).PressAndCloseAsync("起動時のロック…");
            form = await Howdy.FormOf<LockForm>();
            await form.All<RadioButton>().Single(r => r.Text.StartsWith("ロックしない", StringComparison.Ordinal)).ToggleAsync();
            await form.PressAndCloseAsync("OK");
            Assert.Contains("ロックを外すと、ホスト一覧", await Howdy.Answer(ok: true));
            await Howdy.Until(() => app.Main.Get<ToolStripStatusLabel>("_lockChip").Text == "起動時のロック: なし", "ロックが外れた状態", 20);
            Assert.Contains("server-a", File.ReadAllText(dir.Paths.HostsFile));
        }, Seed);
    }

    [UiFact]
    public void ForgottenMasterPassword_StartsWithAnEmptyList_AndKeepsTheLockedFile()
    {
        using var locked = new TempDir();
        using (var seed = new HostRepository(locked.Paths, HostListLock.CreateWithPassword(new string('m', 40))))
        {
            Seed(seed);
        }

        var before = File.ReadAllBytes(locked.Paths.HostsFile);
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            using var unlock = Unlock(app, locked, out var opened);
            await Howdy.Until(() => unlock.Visible, "ロックの画面が出た状態");
            var forgot = unlock.All<LinkLabel>().Single();
            Assert.Equal("マスターパスワードを忘れたとき", forgot.Text);
            await Desktop.ClickAsync(forgot, new Point(20, forgot.Height / 2));
            Assert.Contains("空の一覧で起動しますか?", await Howdy.Answer(ok: false));
            Assert.False(opened.Task.IsCompleted);
            await Desktop.ClickAsync(forgot, new Point(20, forgot.Height / 2));
            await Howdy.Answer(ok: true);
            await Howdy.Until(() => opened.Task.IsCompleted, "空の一覧で開いた状態");
            using var hosts = unlock.Repository!;
            Assert.Empty(hosts.All);
            Assert.True(unlock.StartedEmpty);

            // ロックしたファイルは、別の名前でそのまま残る
            Assert.Equal(before, File.ReadAllBytes(unlock.SetAsidePath!));
        });
    }

    /// <summary>起動したときのロックの画面を、製品と同じように出す (閉じると opened に結果が入る)。</summary>
    private static UnlockForm Unlock(Howdy app, TempDir dir, out TaskCompletionSource<DialogResult> opened)
    {
        var unlock = new UnlockForm(dir.Paths, HostListLock.ReadHeader(dir.Paths.HostsFile)!, app.LockKeys, app.Settings.Current.PreferHelloAtUnlock);
        var done = opened = new TaskCompletionSource<DialogResult>();
        app.Main.BeginInvoke(() => done.SetResult(unlock.ShowDialog()));
        return unlock;
    }

    private static async Task AssertOpenedAsync(UnlockForm unlock, TaskCompletionSource<DialogResult> opened)
    {
        await Howdy.Until(() => opened.Task.IsCompleted, () => $"開いた状態 ({unlock.Get<Label>("_error").Text})", 20);
        Assert.Equal(DialogResult.OK, await opened.Task);
        using var hosts = unlock.Repository!;
        Assert.Equal(["server-a", "server-b"], hosts.All.Select(h => h.Title).Order());
    }

    private static async Task EnterPassphraseAsync(string passphrase)
    {
        var prompt = await FormDriver.TitledAsync("バックアップから戻す");
        await prompt.All<TextBox>().Single().RetypeAsync(passphrase);
        await prompt.PressAndCloseAsync("OK");
    }

    private static async Task OpenBackupMenuAsync(Howdy app, string item)
    {
        await app.ClickToolAsync("バックアップ");
        await FormDriver.ChooseAsync(item);
    }

    /// <summary>ホスト一覧で開いて、接続を始めるまで待つ (相手は返事をしない)。</summary>
    private static async Task StartAsync(Howdy app, HostEntry host)
    {
        await app.SelectInListAsync(host);
        await Keyboard.PressAsync(Keys.Enter);
        await Howdy.Until(() => app.SessionOf(host) is { IsActive: true }, $"{host.Title} への接続を始めた状態");
    }

    private static List<string> Row(ListView list, int index) => list.Items[index].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text).ToList();
}
