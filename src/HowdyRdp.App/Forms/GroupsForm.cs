using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>グループの追加・名前の変更・色・削除・並べ替え。変えたらすぐ保存する。</summary>
internal sealed class GroupsForm : Form
{
    private readonly HostRepository _hosts;
    private readonly ListView _list = new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        Size = new Size(360, 260),
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly ImageList _swatches = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(16, 16) };

    public GroupsForm(HostRepository hosts)
    {
        _hosts = hosts;
        Ui.SetupDialog(this, "グループ");

        _list.SmallImageList = _swatches;
        _list.Columns.Add("名前", 200);
        _list.Columns.Add("色", 90);
        _list.Columns.Add("ホスト", 60, HorizontalAlignment.Right);
        _list.ItemActivate += (_, _) => Rename();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F2)
            {
                Rename();
            }
            else if (e.KeyCode == Keys.Delete)
            {
                Delete();
            }
        };

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(8, 0, 0, 0), WrapContents = false };
        buttons.Controls.Add(Button("追加…", Add));
        buttons.Controls.Add(Button("名前の変更… (F2)", Rename));
        buttons.Controls.Add(Button("色…", ChangeColor));
        buttons.Controls.Add(Button("削除", Delete));
        buttons.Controls.Add(Button("上へ", () => MoveSelected(-1)));
        buttons.Controls.Add(Button("下へ", () => MoveSelected(1)));

        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        row.Controls.Add(_list);
        row.Controls.Add(buttons);

        var stack = Ui.Stack();
        stack.Controls.Add(row);
        stack.Controls.Add(Ui.Note("グループを削除しても、中のホストは消えません (グループなしになります)。ホストをグループに入れるのは、ホストの編集か、一覧の右クリックの「グループへ移す」からです。", 480));
        Controls.Add(stack);

        var close = new Button { Text = "閉じる", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(88, 0) };
        AcceptButton = close;
        CancelButton = close;
        var bottom = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        bottom.Controls.Add(close);
        Controls.Add(bottom);

        Reload();
    }

    private static Button Button(string text, Action action)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(140, 0), Margin = new Padding(0, 0, 0, 4) };
        b.Click += (_, _) => action();
        return b;
    }

    private HostGroup? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as HostGroup : null;

    private void Reload(Guid? select = null)
    {
        select ??= Selected?.Id;
        _list.BeginUpdate();
        _list.Items.Clear();
        _swatches.Images.Clear();
        foreach (var group in _hosts.Groups)
        {
            var key = group.Color ?? "none";
            if (!_swatches.Images.ContainsKey(key))
            {
                _swatches.Images.Add(key, Ui.Swatch(group.Color, 16));
            }

            var item = new ListViewItem(group.Name, key) { Tag = group };
            item.SubItems.Add(HostColors.NameOf(group.Color));
            item.SubItems.Add(_hosts.All.Count(h => h.GroupId == group.Id).ToString());
            item.Selected = group.Id == select;
            _list.Items.Add(item);
        }

        if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0)
        {
            _list.Items[0].Selected = true;
        }

        _list.EndUpdate();
    }

    private void Add()
    {
        var name = Ui.Prompt(this, "グループの追加", "グループの名前 (例: 本番、検証)");
        if (name is null)
        {
            return;
        }

        var group = _hosts.AddGroup(name);
        Reload(group.Id);
    }

    private void Rename()
    {
        if (Selected is not { } group)
        {
            return;
        }

        var name = Ui.Prompt(this, "グループの名前の変更", "グループの名前", group.Name);
        if (name is null)
        {
            return;
        }

        var copy = group.Clone();
        copy.Name = name;
        _hosts.UpdateGroup(copy);
        Reload(group.Id);
    }

    private void ChangeColor()
    {
        if (Selected is not { } group)
        {
            return;
        }

        using var picker = new ColorPickerForm($"グループの色 - {group.Name}", group.Color, "色なし");
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var copy = group.Clone();
        copy.Color = picker.Selected;
        _hosts.UpdateGroup(copy);
        Reload(group.Id);
    }

    private void Delete()
    {
        if (Selected is not { } group)
        {
            return;
        }

        var count = _hosts.All.Count(h => h.GroupId == group.Id);
        var message = count == 0
            ? $"グループ「{group.Name}」を削除しますか?"
            : $"グループ「{group.Name}」を削除しますか?\n中のホスト ({count} 件) は消さず、グループなしにします。";
        if (Ui.Confirm(this, message))
        {
            _hosts.RemoveGroup(group.Id);
            Reload();
        }
    }

    private void MoveSelected(int offset)
    {
        if (Selected is { } group)
        {
            _hosts.MoveGroup(group.Id, offset);
            Reload(group.Id);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _swatches.Dispose();
        }

        base.Dispose(disposing);
    }
}
