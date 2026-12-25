using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>グループの追加・名前の変更・色・接続の設定・親・削除・並べ替え。2 段まで入れ子にできる。変えたらすぐ保存する。</summary>
internal sealed class GroupsForm : Form
{
    private readonly HostRepository _hosts;
    private readonly RdpOptions _defaults;
    private readonly CredentialSourceKind _defaultSource;
    private readonly ListView _list = new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        Size = new Size(640, 300),
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly ImageList _swatches = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(16, 16) };

    public GroupsForm(HostRepository hosts, RdpOptions defaults, CredentialSourceKind defaultSource)
    {
        _defaultSource = defaultSource;
        _hosts = hosts;
        _defaults = defaults;
        Ui.SetupDialog(this, "グループ");

        _list.SmallImageList = _swatches;
        _list.Columns.Add("名前", 190);
        _list.Columns.Add("色", 90);
        _list.Columns.Add("接続の設定", 180);
        _list.Columns.Add("保管先", 100);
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
        buttons.Controls.Add(Button("追加…", () => Add(null)));
        buttons.Controls.Add(Button("この下に追加…", AddChild));
        buttons.Controls.Add(Button("名前の変更… (F2)", Rename));
        buttons.Controls.Add(Button("色…", ChangeColor));
        buttons.Controls.Add(Button("接続の設定…", EditRdp));
        var parentButton = Button("親を変える…", () => { });
        parentButton.Click += (_, _) => ShowParentMenu(parentButton);
        buttons.Controls.Add(parentButton);
        buttons.Controls.Add(Button("削除", Delete));
        buttons.Controls.Add(Button("上へ", () => MoveSelected(-1)));
        buttons.Controls.Add(Button("下へ", () => MoveSelected(1)));

        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        row.Controls.Add(_list);
        row.Controls.Add(buttons);

        var stack = Ui.Stack();
        stack.Controls.Add(row);
        stack.Controls.Add(Ui.Note(
            "グループは 2 段まで入れ子にできます (例: 九州 の下に 本社・福岡支店)。子に色がなければ親の色を使います。\n" +
            "接続の設定とパスワードの保管先は、グループごとに決められます (「接続の設定…」)。決めていないグループとホストは親の設定を使い、どこにもなければ全体の既定値を使います。\n" +
            "グループを削除しても、中のホストは消えません (子のグループなら親へ、いちばん上なら「グループなし」へ移ります)。子のグループは、いちばん上の段に移ります。\n" +
            "ホストをグループに入れるのは、ホストの編集か、一覧の右クリックの「グループへ移す」からです。",
            640));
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

    /// <summary>この画面で、どれかのグループの保管先を KeePassXC にしたか。</summary>
    public bool ChoseKeePassXc { get; private set; }

    private HostGroup? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as HostGroup : null;

    private void Reload(Guid? select = null)
    {
        select ??= Selected?.Id;
        _list.BeginUpdate();
        _list.Items.Clear();
        _swatches.Images.Clear();
        foreach (var group in _hosts.OrderedGroups)
        {
            var color = _hosts.ColorOfGroup(group);
            var key = color ?? "none";
            if (!_swatches.Images.ContainsKey(key))
            {
                _swatches.Images.Add(key, Ui.Swatch(color, 16));
            }

            var child = group.ParentId is not null;
            var item = new ListViewItem((child ? "　└ " : "") + group.Name, key) { Tag = group };
            item.SubItems.Add(child && group.Color is null ? (color is null ? "なし" : "親の色") : HostColors.NameOf(group.Color));
            item.SubItems.Add(RdpText(group));
            item.SubItems.Add(SourceText(group));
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

    private void Add(Guid? parentId)
    {
        var parent = _hosts.FindGroup(parentId);
        var name = Ui.Prompt(this, "グループの追加", parent is null ? "グループの名前 (例: 九州、検証ラボ)" : $"「{parent.Name}」の下に作るグループの名前 (例: 本社、福岡支店)");
        if (name is null)
        {
            return;
        }

        var group = _hosts.AddGroup(name, null, parentId);
        Reload(group.Id);
    }

    /// <summary>選んだグループの下 (子) に足す。子を選んでいたら、その親の下に足す (3 段にはしない)。</summary>
    private void AddChild()
    {
        if (Selected is not { } group)
        {
            Ui.Info(this, "先に、親にするグループを選んでください。");
            return;
        }

        Add(group.ParentId ?? group.Id);
    }

    /// <summary>親を選ぶメニュー。いちばん上の段か、ほかのいちばん上のグループ。</summary>
    private void ShowParentMenu(Control anchor)
    {
        if (Selected is not { } group)
        {
            return;
        }

        var menu = new ContextMenuStrip();
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        var hasChildren = _hosts.ChildrenOf(group.Id).Count > 0;
        void Item(string text, Guid? parentId)
        {
            var item = new ToolStripMenuItem(text) { Checked = group.ParentId == parentId, Enabled = parentId is null || !hasChildren };
            item.Click += (_, _) =>
            {
                if (_hosts.SetParent(group.Id, parentId))
                {
                    Reload(group.Id);
                }
            };
            menu.Items.Add(item);
        }

        Item("(いちばん上の段)", null);
        foreach (var top in _hosts.OrderedGroups.Where(g => g.ParentId is null && g.Id != group.Id))
        {
            Item($"「{top.Name}」の下", top.Id);
        }

        if (hasChildren)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("子のあるグループは、ほかの下に入れられません (2 段まで)") { Enabled = false });
        }

        menu.Show(anchor, new Point(0, anchor.Height));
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

    /// <summary>一覧の「接続の設定」の列。自分の設定なら「自分の設定 (大きさ)」、ほかは受け継ぐ先。</summary>
    private string RdpText(HostGroup group)
    {
        if (group.Rdp is { } own)
        {
            return $"自分の設定 ({own.DesktopWidth} × {own.DesktopHeight})";
        }

        var inherited = _hosts.InheritedRdpOf(group.ParentId);
        return inherited.Group is { } from ? $"「{from.Name}」から" : "全体の既定値";
    }

    /// <summary>一覧の「保管先」の列。受け継いでいるなら、かっこに入れる。</summary>
    private string SourceText(HostGroup group) => group.Source is { } own
        ? CredentialSourceRegistry.DisplayNameOf(own)
        : $"({CredentialSourceRegistry.DisplayNameOf(_hosts.InheritedSourceOf(group.ParentId, _defaultSource).Kind)})";

    private void EditRdp()
    {
        if (Selected is not { } group)
        {
            return;
        }

        using var form = new GroupRdpForm(group, _hosts.InheritedRdpOf(group.ParentId), _defaults, _hosts.InheritedSourceOf(group.ParentId, _defaultSource));
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _hosts.SetGroupRdp(group.Id, form.Rdp);
        ChoseKeePassXc |= _hosts.SetGroupSource(group.Id, form.Source) && form.Source == CredentialSourceKind.KeePassXc;
        Reload(group.Id);
    }

    private void Delete()
    {
        if (Selected is not { } group)
        {
            return;
        }

        var count = _hosts.All.Count(h => h.GroupId == group.Id);
        var children = _hosts.ChildrenOf(group.Id).Count;
        var parent = _hosts.ParentOf(group);
        var message = $"グループ「{group.Name}」を削除しますか?";
        if (count > 0)
        {
            message += parent is null
                ? $"\n中のホスト ({count} 件) は消さず、グループなしにします。"
                : $"\n中のホスト ({count} 件) は消さず、親の「{parent.Name}」に移します。";
        }

        if (children > 0)
        {
            message += $"\n子のグループ ({children} 件) は消さず、いちばん上の段に移します。";
        }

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
