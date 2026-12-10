using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// ホスト一覧の上の見出し (名前・タグ・接続先・メモ)。境目をドラッグすると列の幅が変わる。
/// 境目をダブルクリックすると、その列を最初の幅に戻す。
/// </summary>
internal sealed class HostListHeader : Control
{
    private static readonly Color Back = Color.FromArgb(0xF7, 0xF6, 0xF3);
    private static readonly Color TitleColor = Color.FromArgb(0x55, 0x55, 0x55);
    private static readonly Color Border = Color.FromArgb(0xDD, 0xDB, 0xD5);
    private static readonly string[] Titles = ["名前", "タグ", "接続先", "メモ"];

    private readonly HostListBox _list;
    private int _drag = -1;
    private int _dragStartX;
    private int _dragStartWidth;

    public HostListHeader(HostListBox list)
    {
        _list = list;
        Dock = DockStyle.Top;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = LogicalToDeviceUnits(24);
    }

    /// <summary>ドラッグで幅を変え終えたとき。</summary>
    public event EventHandler? ColumnsChanged;

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Height = LogicalToDeviceUnits(24);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Back);
        using (var pen = new Pen(Border))
        {
            g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        var lefts = _list.ColumnLefts();
        for (var i = 0; i < Titles.Length; i++)
        {
            var right = i < lefts.Length - 1 ? lefts[i + 1] - _list.ColumnGap : Width;
            TextRenderer.DrawText(g, Titles[i], Font, new Rectangle(lefts[i], 0, Math.Max(0, right - lefts[i]), Height), TitleColor, flags);
        }

        using var line = new Pen(Border);
        for (var i = 0; i < 3; i++)
        {
            var x = EdgeOf(i);
            g.DrawLine(line, x, LogicalToDeviceUnits(5), x, Height - LogicalToDeviceUnits(5));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag >= 0)
        {
            var logical = _dragStartWidth + (int)Math.Round((e.X - _dragStartX) * 96.0 / DeviceDpi);
            SetWidth(_drag, Math.Clamp(logical, ListLayout.MinColumn, ListLayout.MaxColumn));
            return;
        }

        Cursor = EdgeAt(e.X) >= 0 ? Cursors.VSplit : Cursors.Default;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || (_drag = EdgeAt(e.X)) < 0)
        {
            return;
        }

        _dragStartX = e.X;
        _dragStartWidth = WidthOf(_drag);
        Capture = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag < 0)
        {
            return;
        }

        _drag = -1;
        Capture = false;
        ColumnsChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var edge = EdgeAt(e.X);
        if (edge < 0)
        {
            return;
        }

        SetWidth(edge, edge switch
        {
            0 => ListLayout.DefaultName,
            1 => ListLayout.DefaultTags,
            _ => ListLayout.DefaultAddress,
        });
        ColumnsChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_drag < 0)
        {
            Cursor = Cursors.Default;
        }
    }

    /// <summary>i 番目の境目 (0: 名前とタグ、1: タグと接続先、2: 接続先とメモ) の x。すきまの真ん中。</summary>
    private int EdgeOf(int i) => _list.ColumnLefts()[i + 1] - (_list.ColumnGap / 2);

    private int EdgeAt(int x)
    {
        var grip = LogicalToDeviceUnits(5);
        for (var i = 2; i >= 0; i--)
        {
            if (Math.Abs(x - EdgeOf(i)) <= grip)
            {
                return i;
            }
        }

        return -1;
    }

    private int WidthOf(int edge) => edge switch
    {
        0 => _list.Columns.NameWidth,
        1 => _list.Columns.TagsWidth,
        _ => _list.Columns.AddressWidth,
    };

    private void SetWidth(int edge, int logical)
    {
        switch (edge)
        {
            case 0:
                _list.Columns.NameWidth = logical;
                break;
            case 1:
                _list.Columns.TagsWidth = logical;
                break;
            default:
                _list.Columns.AddressWidth = logical;
                break;
        }

        Invalidate();
        _list.Invalidate();
    }
}
