using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.App.Tests;

/// <summary>
/// どの画面も、画面の大きさと拡大率によらず使えるか。CI では 100% と 150% で動かす (起動時のロックを解く画面は SettingsTests で押している)。
/// (150% のフル HD で、ホストの編集などの「保存」がタスク バーに隠れて押せなかった)
/// </summary>
public class DialogSizeTests
{
    [UiFact]
    public void EveryDialog_FitsAboveTheTaskbar_WithItsButtonsInReach()
    {
        var problems = Measure("").Problems;
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// 起動したときの (メインの画面の) 拡大率と違う拡大率の画面に出しても、同じ割合の大きさになる。
    /// ノート PC (150%) に外の画面 (100%) をつないだときなど。画面は 1 つしかないので、起動したあとで拡大率を変えて試す。
    /// </summary>
    [UiFact]
    public void Dialogs_KeepTheirProportions_OnADisplayWithAnotherScale()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            return; // 手元の PC の拡大率は変えない
        }

        var before = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_SCALE");
        var start = int.TryParse(before, out var scale) ? scale : 100;
        var other = start == 100 ? 150 : 100;
        var here = Measure("").Sizes;
        Dictionary<string, SizeF> there;
        List<string> wrong;
        SetScale(other);
        try
        {
            Environment.SetEnvironmentVariable("HOWDY_RDP_TEST_SCALE", $"{other}");
            (there, wrong) = Measure($"{other}%-");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOWDY_RDP_TEST_SCALE", before);
            SetScale(start);
        }

        // 高いほうは、画面に収めるために縮むことがあるので、幅で比べる
        wrong.AddRange(here.Where(p => Math.Abs((there[p.Key].Width / p.Value.Width) - 1) > 0.08)
            .Select(p => $"{p.Key}: 100% に直した幅が {p.Value.Width:0} → {there[p.Key].Width:0}"));
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>開いたまま、拡大率の違う画面に動かしても、下のボタンが隠れず、表の列も同じ割合のまま。</summary>
    [UiFact]
    public void OpenDialogs_StayUsable_WhenTheDisplayScaleChanges()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            return; // 手元の PC の拡大率は変えない
        }

        var start = int.TryParse(Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_SCALE"), out var scale) ? scale : 100;
        var other = start == 100 ? 150 : 100;
        using var dir = new TempDir();
        try
        {
            Howdy.Run(dir, async app =>
            {
                var host = new HostEntry { DisplayName = "web01", HostName = "web01.example.invalid", UserName = "takumi" };
                using var edit = new HostEditForm(host, true, new RdpOptions(), app.Hosts);
                using var settings = new SettingsForm(app.Settings.Current, 1, dir.Paths.LogsDirectory, HostListLockKind.None, _ => true);
                using var log = new LogViewerForm(dir.Paths.LogsDirectory);
                Form[] forms = [edit, settings, log];
                foreach (var form in forms)
                {
                    form.Show(app.Main);
                }

                await Task.Delay(300);
                var columns = log.All<ListView>().Single(l => l.VirtualMode).Columns;
                columns[0].Width += log.LogicalToDeviceUnits(40); // 使う人が広げた列は、広げたまま
                var width = columns[0].Width;
                await Task.Run(() => SetScale(other));
                await Howdy.Until(() => forms.All(f => f.DeviceDpi == other * 96 / 100), $"{other}% になった状態");
                await Task.Delay(500);
                Desktop.Shot($"大きさ-開いたまま{other}%");
                var problems = forms.SelectMany(f => Check(f).Select(p => $"{f.Text}: {p}")).ToList();
                Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
                Assert.InRange(columns[0].Width, (width * other / start) - 2, (width * other / start) + 2);
                foreach (var form in forms)
                {
                    form.Close();
                }
            });
        }
        finally
        {
            SetScale(start);
        }
    }

    internal static void SetScale(int percent)
    {
        var script = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!, "tests", "HowdyRdp.App.Tests", "set-scale.ps1");
        using var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pwsh", ["-NoProfile", "-File", script, "-Percent", $"{percent}", "-ForNow"]) { UseShellExecute = false })!;
        Assert.True(run.WaitForExit(60_000));
        Assert.Equal(0, run.ExitCode);
        Thread.Sleep(2000); // タスク バーなどが新しい拡大率で並び直すのを待つ
    }

    /// <summary>どの画面も開いて確かめ、100% に直した大きさと、おかしいところを返す。</summary>
    private static (Dictionary<string, SizeF> Sizes, List<string> Problems) Measure(string shot)
    {
        var sizes = new Dictionary<string, SizeF>();
        var problems = new List<string>();
        var group = new HostGroup { Name = "九州" };
        var host = new HostEntry { DisplayName = "web01", HostName = "web01.example.invalid", UserName = "takumi", GroupId = group.Id, Tags = ["本番"] };
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            void Add(string name, Control control, Size size) => sizes[name] = new SizeF(size.Width * 96f / control.DeviceDpi, size.Height * 96f / control.DeviceDpi);

            Add("ホスト一覧", app.Main, app.Main.Size);
            Add("ホスト一覧のいちばん小さい大きさ", app.Main, app.Main.MinimumSize);
            Add("詳細の欄", app.Main, app.Main.Get<Control>("_detail").Size);
            foreach (var (name, make) in Dialogs(app, host, group, dir))
            {
                using var form = make();
                form.Show(app.Main);
                await Task.Delay(300);
                Desktop.Shot($"大きさ-{shot}{name}");
                Add(name, form, form.ClientSize);
                problems.AddRange(Check(form).Select(p => $"{name}: {p}"));
                foreach (var tabs in form.All<TabControl>().ToList())
                {
                    foreach (TabPage page in tabs.TabPages)
                    {
                        tabs.SelectedTab = page;
                        await Task.Delay(100);
                        problems.AddRange(Check(form).Select(p => $"{name} の「{page.Text}」: {p}"));
                    }
                }

                form.Close();
            }
        }, hosts =>
        {
            hosts.AddGroup(group);
            hosts.Upsert(host);
        });
        return (sizes, problems);
    }

    private static IEnumerable<(string Name, Func<Form> Make)> Dialogs(Howdy app, HostEntry host, HostGroup group, TempDir dir)
    {
        var defaults = new RdpOptions();
        yield return ("ホストの追加", () => new HostEditForm(null, false, defaults, app.Hosts));
        yield return ("ホストの編集", () => new HostEditForm(host, true, defaults, app.Hosts));
        yield return ("ホストの編集 (KeePassXC)", () => new HostEditForm(OnKeePassXc(host), true, defaults, app.Hosts));
        yield return ("KeePassXC を待っている", () => new KeePassXcWaitForm("web01", KeePassXcWait.Associate, () => { }));
        yield return ("KeePassXC のエントリを選ぶ", () => new KeePassXcChooseForm("web01", [new KeePassXcLogin("web01", "takumi", "", "サーバー", "1"), new KeePassXcLogin("web01 管理者", @"EXAMPLE\admin", "", "サーバー", "2")]));
        yield return ("グループ", () => new GroupsForm(app.Hosts, defaults, CredentialSourceKind.BuiltIn));
        yield return ("グループの接続の設定", () => new GroupRdpForm(group, RdpSource.Defaults, defaults, new CredentialSourceChoice(CredentialSourceKind.BuiltIn, RdpSourceKind.Defaults)));
        yield return ("接続の設定", () => new RdpOptionsForm("接続の設定", defaults));
        yield return ("タグの色", () => new TagColorsForm(app.Hosts));
        yield return ("色", () => new ColorPickerForm("色", "#C0392B", "色なし"));
        yield return ("アプリの一覧", () => new RemoteAppsForm("web01", [RemoteAppPresets.All[0]]));
        yield return ("アプリの追加", () => new RemoteAppEditForm(null));
        yield return ("接続先に入れる設定", () => new TargetSettingForm());
        yield return ("パスワードの入力", () => new PasswordPromptForm("web01", "takumi"));
        yield return ("設定", () => new SettingsForm(app.Settings.Current, 1, dir.Paths.LogsDirectory, HostListLockKind.None, _ => true));
        yield return ("起動時のロック", () => new LockForm(HostListLockKind.None));
        yield return ("エクスポート", () => new ExportForm(1, 1, 1));
        yield return ("インポート", () => new ImportForm(new ImportPreview(1, 1, 1, 1, BackupKind.All, true, true), DateTimeOffset.Now, true, ["ログの保存先がこの PC にないので、既定の場所にします。"]));
        yield return ("ログ", () => new LogViewerForm(dir.Paths.LogsDirectory));
    }

    private static HostEntry OnKeePassXc(HostEntry host)
    {
        var copy = host.Clone();
        copy.OwnSource = CredentialSourceKind.KeePassXc;
        copy.KeePassXcEntry = "1";
        return copy;
    }

    private static IEnumerable<string> Check(Form form)
    {
        var area = Screen.FromControl(form).WorkingArea;
        var bounds = Desktop.BoundsOf(form.Handle);
        if (!Rectangle.Inflate(area, 1, 1).Contains(bounds))
        {
            yield return $"画面からはみ出しています ({bounds}。使える範囲は {area})";
        }

        // 下に並ぶボタンは、スクロールしなくても見えている
        foreach (var button in form.Controls.OfType<FlowLayoutPanel>().Where(p => p.Dock == DockStyle.Bottom).SelectMany(p => p.All<Button>()).Where(b => b.Visible))
        {
            if (!form.RectangleToScreen(form.ClientRectangle).Contains(button.RectangleToScreen(button.ClientRectangle)))
            {
                yield return $"「{button.Text}」が見えません";
            }
        }

        foreach (var scroll in form.All<ScrollableControl>().Where(s => s.Visible && s.HorizontalScroll.Visible))
        {
            var widest = scroll.Controls.Cast<Control>().Where(c => c.Visible).MaxBy(c => c.Right + c.Margin.Right);
            yield return $"{scroll.GetType().Name} に横のスクロール バーが出ています (幅 {scroll.ClientSize.Width}。いちばん右は {widest?.GetType().Name}「{widest?.Text}」の {widest?.Right})";
        }

        // 表の見出しが、列の幅に入っている
        foreach (var list in form.All<ListView>().Where(l => l.HeaderStyle != ColumnHeaderStyle.None))
        {
            foreach (ColumnHeader column in list.Columns)
            {
                var need = TextRenderer.MeasureText(column.Text, list.Font).Width;
                if (need > column.Width)
                {
                    yield return $"列「{column.Text}」が狭すぎます ({column.Width} px、文字は {need} px)";
                }
            }
        }
    }
}
