using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using HowdyRdp.App.Forms;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Tests;
using Microsoft.Win32;

namespace HowdyRdp.App.Tests;

/// <summary>
/// ホスト一覧のすりガラス (全面 / 帯だけ / 使わない)。選び方は SettingsTests。CI では 100% と 150% で動かす。
/// CI には画面の部品 (GPU) がなく、すりガラスのところは単色の灰色になる。ぼけ方と透け方の好みは、本物の PC でしか見られない。
/// ここで見るのは、文字・色・ボタンがいつもの絵どおりにガラスへ載っているかと、ガラスの範囲が帯の大きさに合っているか。
/// </summary>
public class GlassTests
{
    /// <summary>
    /// 起動したときの大きさ、せまくしたあと、開いたまま拡大率の違う画面に動かしたあとで見る (画面は 1 つなので、拡大率のほうを変える)。
    /// 拡大率を変えると、WinForms がプロセスに覚えている値も変わるので、CI ではこのテストだけを新しいプロセスで動かす。
    /// </summary>
    [UiFact]
    public void Looks_MatchTheUsualPicture_AfterResizingAndChangingTheScale()
    {
        var start = int.TryParse(Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_SCALE"), out var scale) ? scale : 100;
        var other = start == 100 ? 150 : 100;
        using var dir = new TempDir();
        try
        {
            Run(dir, async app =>
            {
                app.Main.Get<GlassBands>("_glass").Mode = GlassMode.Full;
                var problems = await CheckAsync(app, "はじめの大きさ");

                // せまくして、ガラスのまま選ぶ行を変える (一覧は、選んだ行だけを直接描き直す)
                app.Main.Size = app.Main.LogicalToDeviceUnits(new Size(820, 440));
                await Task.Delay(500);
                app.Main.All<HostListBox>().Single().Focus();
                await Keyboard.PressAsync(Keys.Down);
                await Keyboard.PressAsync(Keys.Down);
                problems.AddRange(await CheckDirectRowsAsync(app));
                problems.AddRange(await CheckAsync(app, "せまくしたあと"));

                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") // 手元の PC の拡大率は変えない
                {
                    app.Main.Size = app.Main.LogicalToDeviceUnits(new Size(1100, 600));
                    await Task.Run(() => DialogSizeTests.SetScale(other));
                    await Howdy.Until(() => app.Main.DeviceDpi == other * 96 / 100, $"{other}% になった状態");
                    await Task.Delay(1000);
                    problems.AddRange(await CheckAsync(app, $"{start}% から {other}% に変えたあと"));
                }

                Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
            });
        }
        finally
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                DialogSizeTests.SetScale(start);
            }
        }
    }

    private static void Run(TempDir dir, Func<Howdy, Task> test, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
        {
            // 「透明効果」を入に (切だと、ガラスのところがほとんど白になり、違いが測れない)
            Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1);
        }

        var office = new HostGroup { Name = "本社", Color = "#C5DAF7" };
        var branch = new HostGroup { Name = "支店", Color = "#C5F7D1" };
        Howdy.Run(dir, test, hosts =>
        {
            hosts.AddGroup(office);
            hosts.AddGroup(branch);
            hosts.Upsert(new HostEntry { DisplayName = "web01", HostName = "192.0.2.10", UserName = @"EXAMPLE\admin", GroupId = office.Id, Tags = ["本番", "AD"], Notes = "社内ポータル", Apps = [new RemoteAppEntry { Name = "メモ帳", Path = "notepad.exe" }] });
            hosts.Upsert(new HostEntry { DisplayName = "test01", HostName = "198.51.100.21", GroupId = office.Id, Tags = ["開発"] });
            hosts.Upsert(new HostEntry { DisplayName = "jump01", HostName = "jump.example.invalid", Port = 13389, GroupId = branch.Id, Tags = ["本番", "監視"] });
            hosts.Upsert(new HostEntry { DisplayName = "home01", HostName = "192.0.2.50" });
        }, name: name);
    }

    private sealed record Look(string Name, Pixels Image);

    /// <summary>3 つの見た目を順に出して撮り、すりガラスを使わない絵と比べる。</summary>
    private static async Task<List<string>> CheckAsync(Howdy app, string when)
    {
        var main = app.Main;
        var strips = main.Controls.OfType<ToolStrip>().ToList();
        var bottom = strips.OfType<StatusStrip>().Single();
        var top = strips.Single(s => s != bottom);
        var search = main.Get<ToolStripTextBox>("_search").TextBox;
        var glassOf = main.Get<GlassBands>("_glass");
        var problems = new List<string>();
        Assert.Equal(GlassMode.Full, glassOf.Mode);
        Assert.True(glassOf.Active);

        await search.RetypeAsync("01"); // どのホストの名前にも入っている
        main.All<HostListBox>().Single().Focus();
        var full = await ShootAsync(app, "全面", when);
        glassOf.Mode = GlassMode.Bands;
        var bands = await ShootAsync(app, "帯だけ", when);
        glassOf.Mode = GlassMode.Off;
        var plain = await ShootAsync(app, "使わない", when);
        glassOf.Mode = GlassMode.Full;

        // 帯の何もないところは、上の端から下の端まで、タイトル バーと同じ素材の色 (ガラスの範囲が帯より狭いと、黒か白が残る)
        var glass = bands.Image[2, top.Height / 2];
        var status = main.Get<ToolStripStatusLabel>("_status");
        TestLog.Write($"[すりガラス] {when}: 中 {main.ClientSize}、上 {top.Bounds}、下 {bottom.Bounds}、下の帯: {string.Join("、", bottom.Items.Cast<ToolStripItem>().Select(i => $"{i.Text} {i.Placement} {i.Bounds}"))}");
        if (status.Placement != ToolStripItemPlacement.Main)
        {
            problems.Add("下の帯の、知らせの文字を出すところがありません");
        }

        var spring = bottom.Items.Cast<ToolStripItem>().Last(i => i != status).Bounds.Right + main.LogicalToDeviceUnits(6);
        foreach (var (where, x, y) in new[]
        {
            ("上の帯の上の端", 2, top.Top),
            ("上の帯の下の端", 2, top.Bottom - 1),
            ("下の帯の上の端", bottom.Left + spring, bottom.Top),
            ("下の帯の下の端", bottom.Left + spring, bottom.Bottom - 1),
            ("タイトル バー", main.ClientSize.Width * 6 / 10, -main.LogicalToDeviceUnits(4)),
        })
        {
            foreach (var look in new[] { bands, full })
            {
                if (Pixels.Distance(look.Image[x, y], glass) > 2)
                {
                    problems.Add($"{look.Name}: {where} ({x}, {y}) が {Pixels.Text(look.Image[x, y])}。ガラスは {Pixels.Text(glass)}");
                }
            }
        }

        if (glass.GetBrightness() > 0.9)
        {
            problems.Add($"ガラスの色が明るすぎて、違いを測れません ({Pixels.Text(glass)})");
        }

        // 一覧と詳細。帯だけなら、いつもと同じ。全面なら、白い地だけが薄くなる
        var bars = new List<Rectangle>(); // スクロール バーは Windows が描くので、不透明のまま
        foreach (var c in main.All<Control>().Where(c => c.Visible && c is not Form))
        {
            var (across, down) = (c.Width - c.ClientSize.Width, c.Height - c.ClientSize.Height);
            var origin = main.PointToClient(c.PointToScreen(Point.Empty));
            if (across > main.LogicalToDeviceUnits(10))
            {
                bars.Add(new Rectangle(origin.X + c.ClientSize.Width, origin.Y, across, c.Height));
            }

            if (down > main.LogicalToDeviceUnits(10))
            {
                bars.Add(new Rectangle(origin.X, origin.Y + c.ClientSize.Height, c.Width, down));
            }
        }

        var content = Rectangle.FromLTRB(1, top.Bottom + 1, main.ClientSize.Width - 1, bottom.Top - 1);
        problems.AddRange(Compare("帯だけ: 一覧と詳細", bands.Image, plain.Image, content, (_, _, c) => c));
        problems.AddRange(Compare("全面: 一覧と詳細", full.Image, plain.Image, content, (x, y, c) => bars.Any(b => b.Contains(x, y)) ? c : OnGlass(c, glass)));

        // 帯の文字。書体の描き方が違うので、文字の量と左右の端で比べる
        var count = 0;
        foreach (var (strip, item) in strips.SelectMany(s => s.Items.Cast<ToolStripItem>().Select(i => (s, i))))
        {
            if (!item.Available || item.Placement != ToolStripItemPlacement.Main || item is ToolStripSeparator || item is ToolStripControlHost || string.IsNullOrEmpty(item.Text))
            {
                continue;
            }

            count++;
            var area = new Rectangle(strip.Left + item.Bounds.Left, strip.Top + item.Bounds.Top, item.Bounds.Width, item.Bounds.Height);
            problems.AddRange(CompareInk($"帯だけ: {item.Text}", bands.Image, plain.Image, area, main));
            problems.AddRange(CompareInk($"全面: {item.Text}", full.Image, plain.Image, area, main));
        }

        Assert.True(count >= 5, $"帯の文字が {count} 個しか見つかりません");
        var box = new Rectangle(main.PointToClient(search.PointToScreen(Point.Empty)), search.ClientSize);
        problems.AddRange(CompareInk("帯だけ: 検索の欄の文字", bands.Image, plain.Image, box, main));
        problems.AddRange(CompareInk("全面: 検索の欄の文字", full.Image, plain.Image, box, main));
        TestLog.Write($"[すりガラス] {when}: {main.DeviceDpi * 100 / 96}%、窓 {main.Size}、帯 {top.Height} と {bottom.Height}、文字 {count} 個、スクロール バー {bars.Count} 本、ガラスの色 {Pixels.Text(glass)}、おかしいところ {problems.Count}");
        return problems.Select(p => $"{when}: {p}").ToList();
    }

    /// <summary>キーで選ぶ行を変えたとき (一覧が、変わった行だけを直接描く) の絵が、全部を描き直した絵と同じか。</summary>
    private static async Task<List<string>> CheckDirectRowsAsync(Howdy app)
    {
        var list = app.Main.All<HostListBox>().Single();
        Assert.True(list.SelectedIndex > 0);
        var rows = await ShootAsync(app, "全面", "行を選んだまま");
        list.Invalidate();
        list.Update();
        var all = await ShootAsync(app, "全面", "行を選んで描き直し");
        var area = new Rectangle(app.Main.PointToClient(list.PointToScreen(Point.Empty)), list.ClientSize);
        return Compare("全面: 選ぶ行を変えたとき", rows.Image, all.Image, area, (_, _, c) => c).ToList();
    }

    private static async Task<Look> ShootAsync(Howdy app, string look, string when)
    {
        await Desktop.FrontAsync(app.Main);
        Cursor.Position = new Point(0, 0); // マウスが載ったときの色が付かないように
        await Task.Delay(1000); // 素材が切り替わるときの、ゆっくり変わる動きが終わるまで
        Assert.True(Desktop.IsFront(app.Main));
        Desktop.Shot($"すりガラス-{app.Main.DeviceDpi * 100 / 96}%-{when}-{look}");
        return new Look(look, Pixels.Of(app.Main));
    }

    /// <summary>いつもの絵の 1 点が、ガラスの上でどう見えるはずか。</summary>
    private static Color OnGlass(Color usual, Color glass)
    {
        var over = Color.FromArgb(GlassBuffer.ToGlass(usual.ToArgb() & 0xFFFFFF, GlassSkin.Veil));
        int Mix(int front, int back) => Math.Min(255, front + (int)Math.Round(back * (255 - over.A) / 255.0));
        return Color.FromArgb(Mix(over.R, glass.R), Mix(over.G, glass.G), Mix(over.B, glass.B));
    }

    private static IEnumerable<string> Compare(string name, Pixels actual, Pixels usual, Rectangle area, Func<int, int, Color, Color> expect)
    {
        var wrong = 0;
        var worst = 0;
        Rectangle? box = null;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var distance = Pixels.Distance(actual[x, y], expect(x, y, usual[x, y]));
                worst = Math.Max(worst, distance);
                if (distance > 4)
                {
                    wrong++;
                    var at = new Rectangle(x, y, 1, 1);
                    box = box is { } b ? Rectangle.Union(b, at) : at;
                }
            }
        }

        if (wrong > area.Width * area.Height / 2000)
        {
            yield return $"{name}: いつもの絵と合わない点が {wrong} 個 (いちばん大きい差 {worst}、{box})";
        }
    }

    private static IEnumerable<string> CompareInk(string name, Pixels actual, Pixels usual, Rectangle area, Control scale)
    {
        area = Rectangle.Inflate(area, -scale.LogicalToDeviceUnits(3), -scale.LogicalToDeviceUnits(3));
        var (a, u) = (actual.Ink(area), usual.Ink(area));
        var allowed = scale.LogicalToDeviceUnits(6) + (area.Width / 20); // ガラスの上の文字は、いつもより 1 割ほど幅が広くなることがある
        if (a.Count < 5 || a.Count < u.Count / 2 || Math.Abs(a.Left - u.Left) > allowed || Math.Abs(a.Right - u.Right) > allowed)
        {
            yield return $"{name}: 文字が違います (ガラス {a}、いつも {u})";
        }
    }

    /// <summary>窓の絵。座標は窓の中 (クライアント) のもので、タイトル バーは負の y。</summary>
    private sealed class Pixels
    {
        private readonly int[] _data;
        private readonly int _width;
        private readonly int _above;

        private Pixels(Bitmap bitmap, int above)
        {
            _width = bitmap.Width;
            _above = above;
            _data = new int[bitmap.Width * bitmap.Height];
            var bits = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(bits.Scan0, _data, 0, _data.Length);
            bitmap.UnlockBits(bits);
        }

        public Color this[int x, int y] => x >= 0 && x < _width && y >= -_above && ((y + _above) * _width) + x < _data.Length
            ? Color.FromArgb(_data[((y + _above) * _width) + x])
            : throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) は、写した範囲 (幅 {_width}、点 {_data.Length}) の外です");

        public static Pixels Of(Form form)
        {
            var above = form.LogicalToDeviceUnits(10);
            var area = form.RectangleToScreen(form.ClientRectangle);
            using var bitmap = Desktop.Capture(new Rectangle(area.X, area.Y - above, area.Width, area.Height + above));
            return new Pixels(bitmap, above);
        }

        public static int Distance(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

        public static string Text(Color c) => $"{c.R},{c.G},{c.B}";

        /// <summary>地の色より十分暗い点 (文字) の数と、左右の端。</summary>
        public (int Count, int Left, int Right) Ink(Rectangle area)
        {
            var ground = this[area.Left, area.Top].GetBrightness();
            var (count, left, right) = (0, int.MaxValue, -1);
            for (var y = area.Top; y < area.Bottom; y++)
            {
                for (var x = area.Left; x < area.Right; x++)
                {
                    if (ground - this[x, y].GetBrightness() > 0.35)
                    {
                        count++;
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                    }
                }
            }

            return count == 0 ? (0, 0, 0) : (count, left, right);
        }
    }
}
