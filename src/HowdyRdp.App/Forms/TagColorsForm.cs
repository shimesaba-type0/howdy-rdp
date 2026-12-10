using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>タグの色を決める (本番は赤、開発は水色 など)。色はタグの名前ごとで、どのホストでも同じ。変えたらすぐ保存する。</summary>
internal sealed class TagColorsForm : Form
{
    private readonly HostRepository _hosts;
    private readonly ListView _list = new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        Size = new Size(380, 300),
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly ImageList _swatches = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(16, 16) };

    public TagColorsForm(HostRepository hosts)
    {
        _hosts = hosts;
        Ui.SetupDialog(this, "タグの色");

        _list.SmallImageList = _swatches;
        _list.Columns.Add("タグ", 200);
        _list.Columns.Add("色", 100);
        _list.Columns.Add("ホスト", 60, HorizontalAlignment.Right);
        _list.ItemActivate += (_, _) => ChangeColor();

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(8, 0, 0, 0), WrapContents = false };
        buttons.Controls.Add(Button("色…", ChangeColor));
        buttons.Controls.Add(Button("色なしにする", ClearColor));

        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        row.Controls.Add(_list);
        row.Controls.Add(buttons);

        var stack = Ui.Stack();
        stack.Controls.Add(row);
        stack.Controls.Add(Ui.Note(
            $"ホストに付けたタグが並びます。タグを付けるのは、ホストの編集からです。\n" +
            $"色が付くのは 1 ホスト {HostTags.MaxColored} 個まで (色つきが先頭に並び、3 個目からは灰色で出ます)。" +
            "ホストの色を決めていないホストは、色つきタグの 1 個目の色が、一覧の左の線とセッションの窓の線の色になります。",
            520));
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
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(120, 0), Margin = new Padding(0, 0, 0, 4) };
        b.Click += (_, _) => action();
        return b;
    }

    private string? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as string : null;

    private void Reload(string? select = null)
    {
        select ??= Selected;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var tag in _hosts.AllTags)
        {
            var color = _hosts.ColorOfTag(tag);
            var key = color ?? "none";
            if (!_swatches.Images.ContainsKey(key))
            {
                _swatches.Images.Add(key, Ui.Swatch(color, 16));
            }

            var item = new ListViewItem(tag, key) { Tag = tag };
            item.SubItems.Add(color is null ? "なし" : HostColors.NameOf(color));
            item.SubItems.Add(_hosts.All.Count(h => h.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            item.Selected = string.Equals(tag, select, StringComparison.OrdinalIgnoreCase);
            _list.Items.Add(item);
        }

        if (_list.SelectedItems.Count == 0 && _list.Items.Count > 0)
        {
            _list.Items[0].Selected = true;
        }

        _list.EndUpdate();
    }

    private void ChangeColor()
    {
        if (Selected is not { } tag)
        {
            return;
        }

        using var picker = new ColorPickerForm($"タグの色 - {tag}", _hosts.ColorOfTag(tag), "色なし");
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _hosts.SetTagColor(tag, picker.Selected);
        Reload(tag);
    }

    private void ClearColor()
    {
        if (Selected is { } tag)
        {
            _hosts.SetTagColor(tag, null);
            Reload(tag);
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
