using HowdyRdp.App.Forms;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.App.Tests;

/// <summary>
/// どの画面も、画面の大きさと拡大率によらず使えるか。CI では 100% と 150% で動かす。
/// (150% のフル HD で、ホストの編集などの「保存」がタスク バーに隠れて押せなかった)
/// </summary>
public class DialogSizeTests
{
    [UiFact]
    public void EveryDialog_FitsAboveTheTaskbar_WithItsButtonsInReach()
    {
        var group = new HostGroup { Name = "九州" };
        var host = new HostEntry { DisplayName = "web01", HostName = "web01.example.invalid", UserName = "takumi", GroupId = group.Id, Tags = ["本番"] };
        using var dir = new TempDir();
        Howdy.Run(dir, async app =>
        {
            var problems = new List<string>();
            foreach (var (name, make) in Dialogs(app, host, group, dir))
            {
                using var form = make();
                form.Show(app.Main);
                await Task.Delay(300);
                Desktop.Shot($"大きさ-{name}");
                problems.AddRange(Check(form).Select(p => $"{name}: {p}"));
                form.Close();
            }

            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }, hosts =>
        {
            hosts.AddGroup(group);
            hosts.Upsert(host);
        });
    }

    private static IEnumerable<(string Name, Func<Form> Make)> Dialogs(Howdy app, HostEntry host, HostGroup group, TempDir dir)
    {
        var defaults = new RdpOptions();
        yield return ("ホストの追加", () => new HostEditForm(null, false, defaults, app.Hosts));
        yield return ("ホストの編集", () => new HostEditForm(host, true, defaults, app.Hosts));
        yield return ("グループ", () => new GroupsForm(app.Hosts, defaults));
        yield return ("グループの接続の設定", () => new GroupRdpForm(group, RdpSource.Defaults, defaults));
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
            yield return $"{scroll.GetType().Name} に横のスクロール バーが出ています";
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
