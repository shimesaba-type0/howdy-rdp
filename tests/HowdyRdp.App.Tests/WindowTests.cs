using HowdyRdp.App.Forms;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>接続しなくても確かめられる画面の動き。</summary>
public class WindowTests
{
    private readonly HostGroup _parent = new() { Name = "九州", Color = "#2563A8" };
    private readonly HostGroup _child;
    private readonly HostGroup _other = new() { Name = "検証ラボ", Color = "#2E8B57" };
    private readonly HostEntry _inParent;
    private readonly HostEntry _inChild;
    private readonly HostEntry _inOther;

    public WindowTests()
    {
        _child = new HostGroup { Name = "福岡", ParentId = _parent.Id };
        _inParent = new HostEntry { DisplayName = "file-01", HostName = "file-01.example.invalid", UserName = "takumi", GroupId = _parent.Id };
        _inChild = new HostEntry { DisplayName = "web-01", HostName = "web-01.example.invalid", UserName = "takumi", GroupId = _child.Id };
        _inOther = new HostEntry { DisplayName = "lab-01", HostName = "lab-01.example.invalid", UserName = "takumi", GroupId = _other.Id };
    }

    private void Seed(HostRepository hosts)
    {
        hosts.AddGroup(_parent);
        hosts.AddGroup(_child);
        hosts.AddGroup(_other);
        hosts.Upsert(_inParent);
        hosts.Upsert(_inChild);
        hosts.Upsert(_inOther);
    }

    [UiFact]
    public void ToolbarButton_OpensAnEmptySessionWindow_AndOnlyOne()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            Assert.Empty(Howdy.SessionForms);
            var form = await app.OpenEmptyAsync();
            Desktop.Shot("05-空のウィンドウ");

            // 接続はしていない。リモートの画面の場所に案内が出ていて、左のツリーにはホストが並んでいる
            Assert.Empty(app.Windows.Sessions);
            var note = form.Get<Label>("_emptyNote");
            Assert.True(note.Visible);
            Assert.Contains("左のツリーから接続先を選んでください", note.Text);
            Assert.False(form.Get<TabControl>("_tabs").Visible);
            Assert.Equal(["file-01", "web-01", "lab-01"], new TreeDriver(form).VisibleHosts.Select(h => h.Title));

            // もう一度押しても、2 枚目は開かず、同じウィンドウが前に出る
            await app.ClickToolAsync("セッションのウィンドウ");
            await Howdy.Until(() => Desktop.IsFront(form), "セッションのウィンドウが前に出た状態");
            Assert.Same(form, Assert.Single(Howdy.SessionForms));
        }, Seed);
    }

    [UiFact]
    public void LongNames_AreCutInTheMiddle_AndHoveringShowsThemWhole()
    {
        // 同じ接続先に、長いドメイン付きのユーザーが 2 つ。名前も長い
        var nightly = new HostEntry { DisplayName = "tokyo-honsha-fileserver-primary-01", HostName = "fs.example.invalid", UserName = @"CORP\svc-backup-nightly-tokyo-honsha-room-a-01", GroupId = _parent.Id };
        var weekly = new HostEntry { DisplayName = "tokyo-honsha-fileserver-primary-01", HostName = "fs.example.invalid", UserName = @"CORP\svc-backup-weekly-tokyo-honsha-room-a-01", GroupId = _parent.Id };
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            Desktop.Shot("11-長い名前");
            var titles = tree.Canvas.Get<string?[]>("_titles");
            var users = tree.Canvas.Get<string?[]>("_users");
            int[] rows = [tree.IndexOf(nightly), tree.IndexOf(weekly)];

            foreach (var i in rows)
            {
                // 2 行の行: ホスト名の行より高い
                Assert.True(tree.RectOf(i).Height > tree.RectOf(tree.IndexOf(_parent)).Height);

                // ホスト名は真ん中が「…」で、前と後ろが残る
                Assert.Contains(MiddleEllipsis.Mark, titles[i]);
                Assert.StartsWith("tokyo", titles[i]);
                Assert.EndsWith("01", titles[i]);
            }

            // ユーザー名はドメインから始まり、後ろが残る。同じ接続先の 2 つは、見分けがつく
            Assert.All(rows, i => Assert.StartsWith("CORP", users[i]));
            Assert.All(rows, i => Assert.Contains(MiddleEllipsis.Mark, users[i]));
            Assert.NotEqual(users[rows[0]], users[rows[1]]);

            // 短い名前は、省略しない
            var file = tree.IndexOf(_inParent);
            Assert.Equal("file-01", titles[file]);
            Assert.Equal("takumi", users[file]);

            // ユーザー名はホスト名より薄い灰色 (#6B7280)。画面に出ている、いちばん濃い点で比べる
            using (var shot = Desktop.Capture(tree.Canvas))
            {
                var row = tree.RectOf(file);
                int S(int v) => tree.Canvas.LogicalToDeviceUnits(v);
                var left = tree.Canvas.Ask<int>("TextLeft", file);
                var title = Darkest(shot, new Rectangle(left, row.Top + S(4), S(40), S(14)));
                var user = Darkest(shot, new Rectangle(left, row.Top + S(21), S(40), S(12)));
                Assert.True(title < 0x50, $"ホスト名の濃さ: {title}");
                Assert.InRange(user, 0x60, 0x90);
            }

            // マウスを乗せると、省略していない名前とユーザー名が出る
            var rect = tree.RectOf(rows[0]);
            Cursor.Position = tree.Canvas.PointToScreen(new Point(rect.Width / 2, rect.Top + (rect.Height / 2)));
            var tip = tree.Pane.Get<ToolTip>("_tip");
            await Howdy.Until(() => tip.GetToolTip(tree.Canvas) == HostTree.TipOf(nightly), () => $"マウスを乗せたときの文: {tip.GetToolTip(tree.Canvas)}");
            Assert.Equal($"tokyo-honsha-fileserver-primary-01\n{nightly.UserName}", tip.GetToolTip(tree.Canvas));
        }, hosts =>
        {
            Seed(hosts);
            hosts.Upsert(nightly);
            hosts.Upsert(weekly);
        });
    }

    [UiFact]
    public void TreeWidth_DraggedWithTheMouse_IsRememberedAfterRestart()
    {
        using var dir = new TempDir();
        var width = 0;
        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            var before = tree.Pane.Width;
            await tree.DragWidthAsync(90);
            width = tree.Pane.Width;
            Assert.InRange(width - before, 80, 100);
            Desktop.Shot("09-幅を広げた");
        }, Seed);

        // 閉じて、もう一度起動しても同じ幅
        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            Assert.Equal(width, tree.Pane.Width);

            // たたんだことも覚える
            await tree.ToggleAsync();
            Assert.True(tree.IsFolded);
            Assert.True(tree.Pane.Width < 60);
        });

        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());
            Assert.True(tree.IsFolded);

            // 開くと、変えた幅に戻る
            await tree.ToggleAsync();
            Assert.False(tree.IsFolded);
            Assert.Equal(width, tree.Pane.Width);
        });
    }

    [UiFact]
    public void ClickingAGroupBand_HidesItsRows_AndClickingAgainShowsThem()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var tree = new TreeDriver(await app.OpenEmptyAsync());

            // 子のグループだけたたむ
            await tree.ClickBandAsync(_child);
            Assert.Equal(["file-01", "lab-01"], tree.VisibleHosts.Select(h => h.Title));
            Assert.True(tree.Rows[tree.IndexOf(_child)].Collapsed);

            // 親をたたむと、中のホストと子のグループがまとめて隠れる。ほかのグループはそのまま
            await tree.ClickBandAsync(_parent);
            Desktop.Shot("10-たたんだ");
            Assert.Equal(["lab-01"], tree.VisibleHosts.Select(h => h.Title));
            Assert.Equal(-1, tree.IndexOf(_child));

            // もう一度押すと戻る (子は、たたんだまま)
            await tree.ClickBandAsync(_parent);
            Assert.Equal(["file-01", "lab-01"], tree.VisibleHosts.Select(h => h.Title));
            await tree.ClickBandAsync(_child);
            Assert.Equal(["file-01", "web-01", "lab-01"], tree.VisibleHosts.Select(h => h.Title));
        }, Seed);
    }

    [UiFact]
    public void GroupSettings_ShowTheirSource_InGroupsHostEditAndDetail()
    {
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            // 何も決めていないうちは、どこも全体の既定値
            await app.SelectInListAsync(_inChild);
            Assert.Equal("全体の既定値 (1920 × 1080)", DetailText(app));

            // 「グループ…」で「九州」だけの設定にして、画面の大きさを変える
            await app.ClickToolAsync("グループ…");
            var groups = await Howdy.FormOf<GroupsForm>();
            var list = groups.All<ListView>().Single();
            Assert.Equal("全体の既定値", RdpColumn(list, "九州"));
            await list.SelectAsync("九州");
            await Desktop.ClickAsync(ButtonOf(groups, "接続の設定…"));

            var edit = await Howdy.FormOf<GroupRdpForm>();
            var useOwn = edit.All<RadioButton>().Single(r => r.Text == "このグループだけの設定を使う");
            Assert.False(useOwn.Checked);
            await Desktop.ClickAsync(useOwn, new Point(8, useOwn.Height / 2));
            Assert.True(useOwn.Checked);
            await Desktop.ClickAsync(ButtonOf(edit, "接続の設定…"));

            var options = await Howdy.FormOf<RdpOptionsForm>();
            var resolution = options.All<ComboBox>().Single(c => c.Items.Cast<object>().Any(i => i.ToString() == "1600 × 900 ピクセル"));
            resolution.SelectedItem = resolution.Items.Cast<object>().Single(i => i.ToString() == "1600 × 900 ピクセル");
            await Desktop.ClickAsync(ButtonOf(options, "OK"));
            await Howdy.Until(() => options.IsDisposed, "接続の設定が閉じた状態");
            await Desktop.ClickAsync(ButtonOf(edit, "OK"));
            await Howdy.Until(() => edit.IsDisposed, "グループの接続の設定が閉じた状態");

            // 12: 決めたグループは「自分の設定」、子は「「九州」から」、ほかは「全体の既定値」。欄からはみ出して切れていない
            Desktop.Shot("12-グループの一覧");
            Assert.Equal("自分の設定 (1600 × 900)", RdpColumn(list, "九州"));
            Assert.Equal("「九州」から", RdpColumn(list, "福岡"));
            Assert.Equal("全体の既定値", RdpColumn(list, "検証ラボ"));
            foreach (ListViewItem item in list.Items)
            {
                Assert.True(TextRenderer.MeasureText(item.SubItems[2].Text, list.Font).Width <= list.Columns[2].Width, $"「{item.SubItems[2].Text}」が欄に入りません。");
            }

            await Desktop.ClickAsync(ButtonOf(groups, "閉じる"));
            await Howdy.Until(() => groups.IsDisposed, "グループの画面が閉じた状態");

            // 14: 詳細に、どこの設定かと大きさ。値が変わると、画面に描かれる行も変わる
            await app.SelectInListAsync(_inOther);
            Assert.Equal("全体の既定値 (1920 × 1080)", DetailText(app));
            var before = DetailRow(app);
            await app.SelectInListAsync(_inChild);
            Desktop.Shot("14-詳細");
            Assert.NotEqual(before, DetailRow(app));
            Assert.Equal("グループ「九州」の設定 (1600 × 900)", DetailText(app));
            AssertDetailFits(app);

            // 13: ホストの編集に、今どのグループの設定か。グループを変えると、その場で変わる
            await app.ClickToolAsync("編集 (F2)");
            var host = await Howdy.FormOf<HostEditForm>();
            Desktop.Shot("13-ホストの編集");
            var inherit = host.All<RadioButton>().Single(r => r.Text.StartsWith("親の設定を使う", StringComparison.Ordinal));
            Assert.True(inherit.Checked);
            Assert.True(inherit.Visible);
            Assert.Equal("親の設定を使う (今はグループ「九州」の設定)", inherit.Text);
            Assert.Contains(host.All<Label>(), l => l.Visible && l.Text == "1600 × 900、32 ビット");
            var group = host.All<ComboBox>().Single(c => c.Items.Cast<object>().Any(i => i.ToString() == "検証ラボ"));
            group.SelectedItem = group.Items.Cast<object>().Single(i => i.ToString() == "検証ラボ");
            Assert.Equal("親の設定を使う (今は全体の既定値)", inherit.Text);
            Assert.Contains(host.All<Label>(), l => l.Visible && l.Text == "1920 × 1080、32 ビット");
            host.DialogResult = DialogResult.Cancel;
            await Howdy.Until(() => host.IsDisposed, "ホストの編集が閉じた状態");
        }, Seed);
    }

    /// <summary>いちばん濃い点の明るさ (0 が黒、255 が白)。</summary>
    private static int Darkest(Bitmap shot, Rectangle area)
    {
        var darkest = 255;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var c = shot.GetPixel(x, y);
                darkest = Math.Min(darkest, (c.R + c.G + c.B) / 3);
            }
        }

        return darkest;
    }

    private static Button ButtonOf(Form form, string text) => form.All<Button>().Single(b => b.Text == text);

    private static string RdpColumn(ListView list, string group) => list.ItemOf(group).SubItems[2].Text;

    /// <summary>詳細の、描く部品が持っている文字。</summary>
    private static string DetailText(Howdy app) => app.Main.All<HostDetailPanel>().Single().Part("DetailBody").Get<HostDetail>("_detail").RdpText;

    /// <summary>詳細の「接続の設定」の行 (上から 2 行目) の、画面に出ている絵。</summary>
    private static string DetailRow(Howdy app)
    {
        var body = app.Main.All<HostDetailPanel>().Single().Part("DetailBody");
        body.Update();
        int S(int v) => body.LogicalToDeviceUnits(v);
        var row = new Rectangle(S(18), body.Get<int>("_infoTop") + S(25), body.Width - S(36), S(18));
        using var shot = Desktop.Capture(body.RectangleToScreen(row));
        using var png = new MemoryStream();
        shot.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png.ToArray()));
    }

    /// <summary>詳細の「接続の設定」の行に、文字が切れずに入る幅があるか。</summary>
    private static void AssertDetailFits(Howdy app)
    {
        var body = app.Main.All<HostDetailPanel>().Single().Part("DetailBody");
        var room = body.Get<Rectangle>("_nameRect").Width - body.LogicalToDeviceUnits(84) - body.LogicalToDeviceUnits(10);
        var need = TextRenderer.MeasureText(DetailText(app), body.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
        Assert.True(need <= room, $"詳細の行 ({room} px) に「{DetailText(app)}」({need} px) が入りません。");
    }
}
