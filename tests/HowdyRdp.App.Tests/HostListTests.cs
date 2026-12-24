using HowdyRdp.App.Forms;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>ホスト一覧の画面。追加・編集・削除、探す、グループとタグ、列の幅、開いて接続。</summary>
public class HostListTests
{
    private const string Secret = "Zz9-test-only-password";
    private readonly HostGroup _kyushu = new() { Name = "九州", Color = "#2563A8" };
    private readonly HostGroup _lab = new() { Name = "検証ラボ" };
    private readonly HostEntry _web;
    private readonly HostEntry _file;
    private readonly HostEntry _loose = new() { DisplayName = "jump01", HostName = "192.0.2.30", Port = 13389, UserName = "takumi" };

    public HostListTests()
    {
        _web = new HostEntry { DisplayName = "web01", HostName = "web01.example.invalid", UserName = "takumi", GroupId = _kyushu.Id, Tags = ["本番", "監視"] };
        _file = new HostEntry { DisplayName = "file01", HostName = "file01.example.invalid", UserName = "takumi", GroupId = _lab.Id, Tags = ["開発"] };
    }

    private void Seed(HostRepository hosts)
    {
        hosts.AddGroup(_kyushu);
        hosts.AddGroup(_lab);
        hosts.Upsert(_web);
        hosts.Upsert(_file);
        hosts.Upsert(_loose);
    }

    [UiFact]
    public void AddEditAndDeleteAHost_WithItsPassword()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.ClickToolAsync("＋ 追加");
            var form = await Howdy.FormOf<HostEditForm>();

            // 接続先が空なら、閉じずにわけを出す
            await form.PressAsync("保存");
            await Task.Delay(300);
            Assert.True(form.Visible);
            Assert.True(form.Get<Label>("_hostError") is { Visible: true, Text.Length: > 0 });

            // 「ホスト:ポート」と打って次の欄へ移ると、ポートの欄に分かれる
            await form.Get<TextBox>("_displayName").RetypeAsync("web01");
            await form.Get<TextBox>("_hostName").RetypeAsync("192.0.2.10:3390");
            await Keyboard.PressAsync(Keys.Tab);
            Assert.Equal("192.0.2.10", form.Get<TextBox>("_hostName").Text);
            Assert.Equal(3390, form.Get<NumericUpDown>("_port").Value);
            Assert.False(form.Get<Label>("_hostError").Visible);
            await form.Get<TextBox>("_userName").RetypeAsync("takumi");
            await form.Get<TextBox>("_password").RetypeAsync(Secret);
            Desktop.Shot("一覧-ホストの追加");

            // はじめて保存するときは、鍵を作る説明が出る。進めると、一覧に出る
            await form.PressAsync("保存");
            Assert.Contains("はじめて内蔵に保存するので、このPC専用の鍵を作ります。", await Howdy.Answer(ok: true));
            await Howdy.Until(() => Titles(app).SequenceEqual(["web01"]), "一覧に web01 が出た状態");
            var host = Assert.Single(app.Hosts.All);
            Assert.Equal(("192.0.2.10", 3390, "takumi"), (host.HostName, host.Port, host.UserName));
            Assert.True(app.Vault.HasPassword(host.Id));
            Assert.Equal(Secret, await app.Vault.GetPasswordAsync(host.Id));
            Assert.Equal("内蔵 1 件", app.Main.Get<ToolStripStatusLabel>("_vaultChip").Text);
            AssertNotOnDisk(dir, Secret);

            // F2 で編集。パスワードの欄に触らなければ、Hello を聞かず、パスワードもそのまま
            var asked = app.Keys.AskedCount;
            await app.SelectInListAsync(host);
            await Keyboard.PressAsync(Keys.F2);
            form = await Howdy.FormOf<HostEditForm>();
            Assert.Equal("保存済み (変えるときだけ入力)", form.Get<TextBox>("_password").PlaceholderText);
            await form.Get<TextBox>("_displayName").RetypeAsync("web02");
            await Keyboard.PressAsync(Keys.Enter);
            await form.ClosedAsync();
            await Howdy.Until(() => Titles(app).SequenceEqual(["web02"]), "名前が web02 になった状態");
            Assert.Equal(asked, app.Keys.AskedCount);
            Assert.True(app.Vault.HasPassword(host.Id));

            // キャンセルなら、変えた名前は捨てる
            await app.ClickToolAsync("編集 (F2)");
            form = await Howdy.FormOf<HostEditForm>();
            await form.Get<TextBox>("_displayName").RetypeAsync("web03");
            await Keyboard.PressAsync(Keys.Escape);
            await form.ClosedAsync();
            Assert.Equal(["web02"], Titles(app));

            // Delete キーは確認してから。キャンセルなら残る
            await app.SelectInListAsync(host);
            await Keyboard.PressAsync(Keys.Delete);
            Assert.Contains("「web02」を削除しますか?", await Howdy.Answer(ok: false));
            Assert.Equal(["web02"], Titles(app));

            // 詳細の「削除…」はその場で確認。「やめる」なら残り、押すとパスワードごと消える
            var detail = app.Main.All<HostDetailPanel>().Single();
            await Desktop.ClickAsync(detail.Get<Button>("_delete"));
            await Desktop.ClickAsync(detail.Get<Button>("_cancelDelete"));
            Assert.Equal(["web02"], Titles(app));
            await Desktop.ClickAsync(detail.Get<Button>("_delete"));
            Assert.Equal("web02 を削除", detail.Get<Button>("_doDelete").Text);
            await Desktop.ClickAsync(detail.Get<Button>("_doDelete"));
            await Howdy.Until(() => app.Hosts.All.Count == 0 && Titles(app).Count == 0, "一覧から消えた状態");
            Assert.False(app.Vault.HasPassword(host.Id));
        });
    }

    /// <summary>下の帯の知らせの文字が、右下の (大きさを変える) つまみに押し出されずに出る。拡大率 150% で起動すると、出なかった。</summary>
    [UiFact]
    public void StatusMessage_HasItsPlaceInTheBottomBand()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, app =>
        {
            var status = app.Main.Get<ToolStripStatusLabel>("_status");
            var strip = (StatusStrip)status.Owner!;
            var where = $"{status.Placement} {status.Bounds}。下の帯は {strip.ClientSize}、つまみは {strip.SizeGripBounds}";
            Assert.True(status.Placement == ToolStripItemPlacement.Main, $"知らせの欄が出ていません: {where}");
            Assert.False(status.Bounds.IntersectsWith(strip.SizeGripBounds), $"知らせの欄がつまみに重なっています: {where}");
            Assert.True(status.Width >= TextRenderer.MeasureText("web01 に接続しています…", status.Font).Width, $"知らせの欄が狭すぎます: {where}");
            return Task.CompletedTask;
        }, Seed);
    }

    [UiFact]
    public void Search_FindsByNameAddressTagAndId_EvenInACollapsedGroup()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            Assert.Equal(["web01", "file01", "jump01"], Titles(app));
            await ClickBandAsync(app, _kyushu);
            Assert.Equal(["file01", "jump01"], Titles(app));

            var box = app.Main.Get<ToolStripTextBox>("_search").TextBox;
            foreach (var (query, expected) in new[]
            {
                ("WEB", "web01"),
                ("192.0.2.30:13389", "jump01"),
                ("開発", "file01"),
                (HostEntry.ShortIdOf(_web.Id), "web01"),
            })
            {
                await box.RetypeAsync(query);
                Assert.True(Titles(app).SequenceEqual([expected]), $"「{query}」で出たもの: {string.Join("、", Titles(app))}");
            }

            await box.RetypeAsync("ありません");
            Assert.Empty(Titles(app));

            // 消すと元に戻る。たたんだグループは、たたんだまま
            await Keyboard.PressAsync(Keys.ControlKey, Keys.A);
            await Keyboard.PressAsync(Keys.Delete);
            Assert.Equal(["file01", "jump01"], Titles(app));
        }, Seed);

        // 起動し直しても、たたんだまま。押すと開く
        Howdy.Run(dir, async app =>
        {
            Assert.Equal(["file01", "jump01"], Titles(app));
            await ClickBandAsync(app, _kyushu);
            Assert.Equal(["web01", "file01", "jump01"], Titles(app));
        });
    }

    [UiFact]
    public void RightClick_MovesToAnotherGroup_AndMarksAsFavorite()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.RightClickInListAsync(_loose);
            await FormDriver.ChooseAsync("グループへ移す");
            await FormDriver.ChooseAsync("検証ラボ");
            await Howdy.Until(() => app.Hosts.Find(_loose.Id)!.GroupId == _lab.Id, "検証ラボに移った状態");
            Assert.Equal(["web01", "file01", "jump01"], Titles(app));
            Assert.DoesNotContain(Rows(app).OfType<GroupListRow>(), g => g.Group is null);

            // 新しいグループを作って、そこへ移す
            await app.RightClickInListAsync(_loose);
            await FormDriver.ChooseAsync("グループへ移す");
            await FormDriver.ChooseAsync("新しいグループ…");
            var prompt = await FormDriver.TitledAsync("グループの追加");
            await prompt.All<TextBox>().Single().RetypeAsync("東京");
            await prompt.PressAndCloseAsync("OK");
            await Howdy.Until(() => app.Hosts.GroupOf(app.Hosts.Find(_loose.Id)!)?.Name == "東京", "東京に移った状態");

            // お気に入り。ツリーのいちばん上にも出る
            await app.RightClickInListAsync(_web);
            await FormDriver.ChooseAsync(HostMenuState.FavoriteText(false));
            await Howdy.Until(() => app.Hosts.Find(_web.Id)!.Favorite, "お気に入りに入った状態");
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            Assert.Equal(2, tree.VisibleHosts.Count(h => h.Id == _web.Id));
            Assert.Equal(_web.Id, tree.VisibleHosts[0].Id);
        }, Seed);
    }

    [UiFact]
    public void AppsToOpen_AreAddedInHostEdit_AndGetAButtonInTheDetail()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.SelectInListAsync(_loose);
            await app.ClickToolAsync("編集 (F2)");
            var edit = await Howdy.FormOf<HostEditForm>();
            await edit.PressAsync("アプリの一覧…");
            var apps = await Howdy.FormOf<RemoteAppsForm>();

            // パスが空なら断る
            await apps.PressAsync("追加…");
            var add = await Howdy.FormOf<RemoteAppEditForm>();
            await add.PressAsync("OK");
            await Howdy.Until(() => add.Get<Label>("_error") is { Visible: true, Text.Length: > 0 }, "わけが出た状態");
            Assert.True(add.Visible);

            // 自分で打って足す
            await add.Get<TextBox>("_name").RetypeAsync("mail");
            await add.Get<TextBox>("_path").RetypeAsync(@"C:\Tools\mail.exe");
            await add.PressAndCloseAsync("OK");

            // Windows に入っているアプリから選んで足す
            await apps.PressAsync("追加…");
            add = await Howdy.FormOf<RemoteAppEditForm>();
            var preset = add.All<ComboBox>().Single();
            preset.SelectedIndex = 1;
            var name = add.Get<TextBox>("_name").Text;
            Assert.NotEmpty(name);
            Assert.StartsWith(@"C:\", add.Get<TextBox>("_path").Text);
            await add.PressAndCloseAsync("OK");
            await apps.PressAsync("上へ");
            await apps.PressAndCloseAsync("OK");
            Assert.Contains(edit.All<Label>(), l => l.Text == $"2 個: {name}、mail");
            await edit.PressAndCloseAsync("保存");

            // 並べた順に、詳細のボタンになる
            Assert.Equal([name, "mail"], app.Hosts.Find(_loose.Id)!.Apps.Select(a => a.Title));
            var buttons = app.Main.All<HostDetailPanel>().Single().Part("DetailBody").Get<List<Button>>("_appButtons");
            Assert.Equal([$"▶ {name}", "▶ mail"], buttons.Where(b => b.Visible && b.Tag is RemoteAppEntry).Select(b => b.Text));
            Desktop.Shot("一覧-アプリのボタン");
        }, Seed);
    }

    [UiFact]
    public void Groups_AddRenameColorReorderAndDelete_KeepTheHosts()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await app.ClickToolAsync("グループ…");
            var form = await Howdy.FormOf<GroupsForm>();
            var list = form.All<ListView>().Single();

            // 追加と、その下に追加
            await form.PressAsync("追加…");
            await NameAsync("グループの追加", "東京");
            Assert.True(list.ItemOf("東京").Selected);
            await form.PressAsync("この下に追加…");
            await NameAsync("グループの追加", "本社");
            var tokyo = app.Hosts.Groups.Single(g => g.Name == "東京");
            Assert.Equal(tokyo.Id, app.Hosts.Groups.Single(g => g.Name == "本社").ParentId);

            // 名前の変更 (F2 のボタン)
            await list.SelectAsync("東京");
            await form.PressAsync("名前の変更… (F2)");
            await NameAsync("グループの名前の変更", "関東");
            Assert.Equal("関東", app.Hosts.FindGroup(tokyo.Id)!.Name);

            // 色。子は親の色になる
            await form.PressAsync("色…");
            var picker = await Howdy.FormOf<ColorPickerForm>();
            var (name, hex) = HostColors.Palette[^1];
            await Desktop.ClickAsync(picker.All<Button>().Single(b => b.AccessibleName == name));
            await picker.PressAndCloseAsync("OK");
            Assert.Equal(hex, app.Hosts.FindGroup(tokyo.Id)!.Color);
            Assert.Equal(name, list.ItemOf("関東").SubItems[1].Text);
            Assert.Equal("親の色", list.ItemOf("本社").SubItems[1].Text);
            Desktop.Shot("一覧-グループ");

            // 並べ替え
            await list.SelectAsync("関東");
            await form.PressAsync("上へ");
            Assert.Equal(["九州", "関東", "本社", "検証ラボ"], app.Hosts.OrderedGroups.Select(g => g.Name));

            // 消しても、中のホストは残って「グループなし」へ
            await list.SelectAsync("九州");
            await form.PressAsync("削除");
            Assert.Contains("中のホスト (1 件) は消さず、グループなしにします。", await Howdy.Answer(ok: true));
            await Howdy.Until(() => app.Hosts.Groups.All(g => g.Name != "九州"), "九州が消えた状態");
            await form.PressAndCloseAsync("閉じる");
            Assert.Null(app.Hosts.Find(_web.Id)!.GroupId);
            Assert.Equal(["file01", "jump01", "web01"], Titles(app));
        }, Seed);
    }

    [UiFact]
    public void TagColor_ShowsOnTheHostLine()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            Assert.Null(RowOf(app, _loose).LineColor);
            await app.ClickToolAsync("タグの色…");
            var form = await Howdy.FormOf<TagColorsForm>();
            await form.All<ListView>().Single().SelectAsync("開発");
            await form.PressAsync("色…");
            var picker = await Howdy.FormOf<ColorPickerForm>();
            var (name, hex) = HostColors.Palette[^1];
            await Desktop.ClickAsync(picker.All<Button>().Single(b => b.AccessibleName == name));
            await picker.PressAndCloseAsync("OK");
            await form.PressAndCloseAsync("閉じる");

            // 開発のタグがあるホストだけ、左の線がその色で描かれている
            Assert.Equal(hex, RowOf(app, _file).LineColor);
            Assert.NotEqual(hex, RowOf(app, _web).LineColor);
            await app.SelectInListAsync(_loose);
            var list = app.Main.All<HostListBox>().Single();
            list.Update();
            using var shot = Desktop.Capture(list.RectangleToScreen(RectOf(list, _file)));
            Desktop.Shot("一覧-タグの色");
            Assert.True(Desktop.Count(shot, new Rectangle(0, 0, list.LogicalToDeviceUnits(5), shot.Height), ColorTranslator.FromHtml(hex)) > shot.Height, "左の線がタグの色ではありません。");
        }, Seed);
    }

    [UiFact]
    public void ColumnWidths_DetailWidth_AndWindowPlace_AreRememberedAfterRestart()
    {
        using var dir = new TempDir();
        var name = 0;
        var detail = 0;
        var bounds = Rectangle.Empty;
        Howdy.Run(dir, async app =>
        {
            app.Main.Bounds = bounds = new Rectangle(120, 80, 1300, 700);
            var list = app.Main.All<HostListBox>().Single();
            var header = app.Main.All<HostListHeader>().Single();

            // 見出しの境目を引く
            name = list.Columns.NameWidth;
            await DragEdgeAsync(header, header.LogicalToDeviceUnits(60));
            Assert.InRange(list.Columns.NameWidth - name, 50, 70);
            name = list.Columns.NameWidth;

            // 詳細との境目を引く
            var splitter = app.Main.All<Splitter>().Single();
            var panel = app.Main.All<HostDetailPanel>().Single();
            detail = panel.Width;
            var from = splitter.PointToScreen(new Point(splitter.Width / 2, splitter.Height / 2));
            await Desktop.FrontAsync(app.Main);
            await Desktop.DragAsync(from, new Point(from.X - 80, from.Y));
            Assert.InRange(panel.Width - detail, 70, 90);
            detail = panel.Width;
        }, Seed);

        Howdy.Run(dir, async app =>
        {
            var list = app.Main.All<HostListBox>().Single();
            Assert.Equal(bounds, app.Main.Bounds);
            Assert.Equal(name, list.Columns.NameWidth);
            Assert.InRange(app.Main.All<HostDetailPanel>().Single().Width, detail - 1, detail + 1);

            // 境目をダブルクリックすると、既定の幅に戻る
            var header = app.Main.All<HostListHeader>().Single();
            await Desktop.ClickAsync(header, new Point(header.Ask<int>("EdgeOf", 0), header.Height / 2), twice: true);
            Assert.Equal(ListLayout.DefaultName, list.Columns.NameWidth);
        });
    }

    [UiFact]
    public void DoubleClickEnterAndTheBigButton_Connect_AndTheSecondTimeSwitches()
    {
        using var silent = new SilentServer();
        foreach (var host in new[] { _web, _file, _loose })
        {
            host.HostName = "127.0.0.3";
            host.Port = silent.Port;
        }

        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            await DoubleClickAsync(app, _web);
            await Howdy.Until(() => app.SessionOf(_web) is { IsActive: true }, "ダブルクリックで接続を始めた状態");
            await app.SelectInListAsync(_file);
            await Keyboard.PressAsync(Keys.Enter);
            await Howdy.Until(() => app.SessionOf(_file) is { IsActive: true }, "Enter で接続を始めた状態");
            await app.SelectInListAsync(_loose);
            await Desktop.ClickAsync(app.Main.All<HostDetailPanel>().Single().Part("ConnectButton"));
            await Howdy.Until(() => app.SessionOf(_loose) is { IsActive: true }, "詳細のボタンで接続を始めた状態");

            // もう一度開いても、2 本目はつながず、そのタブに切り替わる
            var tabs = Assert.Single(Howdy.SessionForms).Get<TabControl>("_tabs");
            Assert.Equal(3, tabs.TabCount);
            var asked = app.Keys.AskedCount;
            await DoubleClickAsync(app, _web);
            await Howdy.Until(() => ReferenceEquals(app.SessionOf(_web)!.Parent, tabs.SelectedTab), "web01 のタブに切り替わった状態");
            Assert.Equal(3, tabs.TabCount);
            Assert.Equal(asked, app.Keys.AskedCount);
        }, Seed, new Dictionary<Guid, string> { [_web.Id] = "not-used", [_file.Id] = "not-used", [_loose.Id] = "not-used" });
    }

    private static IReadOnlyList<HostListRow> Rows(Howdy app) => app.Main.All<HostListBox>().Single().Items.Cast<HostListRow>().ToList();

    private static IReadOnlyList<string> Titles(Howdy app) => Rows(app).OfType<HostItemRow>().Select(r => r.Host.Title).ToList();

    private static HostItemRow RowOf(Howdy app, HostEntry host) => Rows(app).OfType<HostItemRow>().Single(r => r.Host.Id == host.Id);

    private static Rectangle RectOf(HostListBox list, HostEntry host) =>
        list.GetItemRectangle(Enumerable.Range(0, list.Items.Count).Single(i => list.Items[i] is HostItemRow row && row.Host.Id == host.Id));

    private static async Task DoubleClickAsync(Howdy app, HostEntry host)
    {
        var list = app.Main.All<HostListBox>().Single();
        var rect = RectOf(list, host);
        await Desktop.ClickAsync(list, new Point(rect.Left + 40, rect.Top + (rect.Height / 2)), twice: true);
    }

    private static async Task ClickBandAsync(Howdy app, HostGroup group)
    {
        var list = app.Main.All<HostListBox>().Single();
        var rect = list.GetItemRectangle(Enumerable.Range(0, list.Items.Count).Single(i => list.Items[i] is GroupListRow row && row.Group?.Id == group.Id));
        await Desktop.ClickAsync(list, new Point(rect.Left + 60, rect.Top + (rect.Height / 2)));
    }

    private static async Task DragEdgeAsync(HostListHeader header, int delta)
    {
        await Desktop.FrontAsync(header);
        var from = header.PointToScreen(new Point(header.Ask<int>("EdgeOf", 0), header.Height / 2));
        await Desktop.DragAsync(from, new Point(from.X + delta, from.Y));
    }

    /// <summary>名前を聞く小さな画面に打って OK を押す。</summary>
    private static async Task NameAsync(string title, string name)
    {
        var prompt = await FormDriver.TitledAsync(title);
        await prompt.All<TextBox>().Single().RetypeAsync(name);
        await prompt.PressAndCloseAsync("OK");
    }

    /// <summary>保存したどのファイルにも、その文字がそのまま入っていない。</summary>
    internal static void AssertNotOnDisk(TempDir dir, string secret)
    {
        foreach (var file in Directory.EnumerateFiles(dir.Path, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(secret, File.ReadAllText(file));
        }
    }
}
