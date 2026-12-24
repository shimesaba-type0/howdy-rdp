using System.Drawing.Drawing2D;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>ホスト一覧の 1 行 (グループの見出しか、ホスト)。</summary>
internal abstract class HostListRow
{
}

/// <summary>グループの見出し。グループの色の帯。子のグループは字下げして少し淡く。</summary>
internal sealed class GroupListRow : HostListRow
{
    /// <summary>null なら「グループなし」。</summary>
    public HostGroup? Group { get; init; }

    public string Name { get; init; } = "";

    /// <summary>帯の色 (子で色がなければ親の色)。null なら灰色。</summary>
    public string? Color { get; init; }

    public bool IsChild { get; init; }

    /// <summary>色を親から借りている。</summary>
    public bool InheritsColor { get; init; }

    public int Count { get; init; }

    public bool Collapsed { get; init; }

    public string Key => Group is null ? "group:none" : "group:" + Group.Id.ToString("N");
}

/// <summary>ホストの行。</summary>
internal sealed class HostItemRow : HostListRow
{
    public required HostEntry Host { get; init; }

    /// <summary>左の線の色 (ホストの色か、色つきタグの 1 個目)。</summary>
    public string? LineColor { get; init; }

    public IReadOnlyList<(string Name, string? Color)> Tags { get; init; } = [];

    /// <summary>同じ接続先 (ホスト名・ポート) のホストがほかにもあるので、名前の後ろにユーザーを出す。</summary>
    public bool ShowUser { get; init; }

    public bool Connected { get; init; }
}

/// <summary>
/// ホスト一覧 (C 案)。選択とキー操作は ListBox のまま、行と見出しだけ自分で描く。
/// 見出しはクリック・Enter・左右の矢印キーで開閉、ホストはダブルクリックか Enter で接続。
/// </summary>
internal sealed class HostListBox : ListBox
{
    private static readonly Color Neutral = Color.FromArgb(0xEC, 0xEB, 0xE7);
    private static readonly Color SelectedBack = Color.FromArgb(0xDC, 0xE8, 0xF8);
    private static readonly Color SelectedLine = Color.FromArgb(0x25, 0x63, 0xA8);
    private static readonly Color RowLine = Color.FromArgb(0xF0, 0xF0, 0xF0);
    private static readonly Color Dark = Color.FromArgb(0x20, 0x21, 0x24);
    private static readonly Color Muted = Color.FromArgb(0x55, 0x55, 0x55);
    private static readonly Color Address = Color.FromArgb(0x33, 0x33, 0x33);

    private readonly ToolTip _tip = new();
    private readonly Dictionary<int, (Rectangle Rect, string Text)> _more = [];
    private int _tipIndex = -1;
    private Font? _bold;
    private Font? _small;
    private Font? _smallBold;
    private Font? _mono;
    private Font? _monoSmallBold;

    public HostListBox()
    {
        DrawMode = DrawMode.OwnerDrawVariable;
        IntegralHeight = false;
        BorderStyle = BorderStyle.None;
        BackColor = Color.White;
    }

    /// <summary>ホストをダブルクリックか Enter で開いた。</summary>
    public event EventHandler<HostEntry>? HostActivated;

    /// <summary>見出しを開閉した。</summary>
    public event EventHandler<GroupListRow>? GroupToggled;

    public HostEntry? SelectedHost => (SelectedItem as HostItemRow)?.Host;

    public GroupListRow? SelectedGroupRow => SelectedItem as GroupListRow;

    /// <summary>
    /// 行を入れ直す。選んでいたもの (ホストの Id か見出しのキー) とスクロールの位置はそのまま。
    /// 選んでいたものがなくなったら、最初のホストを選ぶ。
    /// </summary>
    public void SetRows(IReadOnlyList<HostListRow> rows, object? selectKey)
    {
        var top = TopIndex;
        BeginUpdate();
        try
        {
            HideTip();
            _more.Clear();
            Items.Clear();
            foreach (var row in rows)
            {
                Items.Add(row);
            }

            var index = rows.ToList().FindIndex(r => KeyOf(r).Equals(selectKey));
            if (index < 0)
            {
                index = rows.ToList().FindIndex(r => r is HostItemRow);
            }

            if (index >= 0)
            {
                SelectedIndex = index;
            }

            if (Items.Count > 0)
            {
                TopIndex = Math.Clamp(top, 0, Items.Count - 1);
            }
        }
        finally
        {
            EndUpdate();
        }
    }

    /// <summary>行を見分けるキー。ホストは Id、見出しは文字列。</summary>
    public static object KeyOf(HostListRow? row) => row switch
    {
        HostItemRow h => h.Host.Id,
        GroupListRow g => g.Key,
        _ => "",
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tip.Dispose();
            DisposeFonts();
        }

        base.Dispose(disposing);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        DisposeFonts();
        base.OnFontChanged(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);

        // タグの列の幅は一覧の幅で変わる
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Enter or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (SelectedItem is HostItemRow h && e.KeyCode == Keys.Enter)
        {
            HostActivated?.Invoke(this, h.Host);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (SelectedItem is GroupListRow g
            && (e.KeyCode is Keys.Enter or Keys.Space
                || (e.KeyCode == Keys.Left && !g.Collapsed)
                || (e.KeyCode == Keys.Right && g.Collapsed)))
        {
            GroupToggled?.Invoke(this, g);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // 右クリックでも、その行を選んでからメニューを出す
        if (e.Button == MouseButtons.Right)
        {
            var index = IndexFromPoint(e.Location);
            if (index >= 0 && GetItemRectangle(index).Contains(e.Location))
            {
                SelectedIndex = index;
            }
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && RowAt(e.Location) is GroupListRow g)
        {
            GroupToggled?.Invoke(this, g);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && RowAt(e.Location) is HostItemRow h)
        {
            HostActivated?.Invoke(this, h.Host);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        // 「+2」に乗せたら、隠れているタグを出す
        var index = IndexFromPoint(e.Location);
        if (index >= 0 && _more.TryGetValue(index, out var more) && more.Rect.Contains(e.Location))
        {
            if (_tipIndex != index)
            {
                _tipIndex = index;
                _tip.Show(more.Text, this, e.X + 12, e.Y + 18, 15_000);
            }
        }
        else
        {
            HideTip();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        HideTip();
        base.OnMouseLeave(e);
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e)
    {
        var row = e.Index >= 0 && e.Index < Items.Count ? Items[e.Index] : null;
        e.ItemHeight = LogicalToDeviceUnits(row switch
        {
            GroupListRow { IsChild: true } => 26,
            GroupListRow => 30,
            _ => 34,
        });
        base.OnMeasureItem(e);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count)
        {
            using var back = new SolidBrush(BackColor);
            e.Graphics.FillRectangle(back, e.Bounds);
            return;
        }

        EnsureFonts();
        var selected = (e.State & DrawItemState.Selected) != 0;
        switch (Items[e.Index])
        {
            case GroupListRow g:
                _more.Remove(e.Index);
                DrawGroup(e.Graphics, g, e.Bounds, selected);
                break;
            case HostItemRow h:
                DrawHost(e.Graphics, e.Index, h, e.Bounds, selected);
                break;
        }
    }

    private HostListRow? RowAt(Point p)
    {
        var index = IndexFromPoint(p);
        return index >= 0 && index < Items.Count && GetItemRectangle(index).Contains(p) ? Items[index] as HostListRow : null;
    }

    private void HideTip()
    {
        if (_tipIndex >= 0)
        {
            _tip.Hide(this);
            _tipIndex = -1;
        }
    }

    private int S(int logical) => LogicalToDeviceUnits(logical);

    /// <summary>列の幅 (96 DPI での値)。上の見出しの境目をドラッグして変える。</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ListLayout Columns { get; set; } = new();

    /// <summary>列の左端 (色の線とすきまのあと)。</summary>
    internal int FirstColumnLeft => S(5) + S(10);

    /// <summary>列と列のすきま。</summary>
    internal int ColumnGap => S(10);

    /// <summary>名前・タグ・接続先・メモの列の左端 (この一覧の中の x)。</summary>
    internal int[] ColumnLefts()
    {
        var name = FirstColumnLeft;
        var tags = name + S(Columns.NameWidth) + ColumnGap;
        var address = tags + S(Columns.TagsWidth) + ColumnGap;
        var memo = address + S(Columns.AddressWidth) + ColumnGap;
        return [name, tags, address, memo];
    }

    /// <summary>
    /// 1 行の文字の幅。省略 (…) や上下中央の指定を付けずに、広い枠で測る。
    /// 0.1.43 では Size.Empty と省略の指定で測っていたため、1 文字ぶんほどの幅が返り、名前などが「j…」に切れていた。
    /// </summary>
    internal static int TextWidth(IDeviceContext g, string text, Font font) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), MeasureFlags).Width;

    private const TextFormatFlags MeasureFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    private void DrawGroup(Graphics g, GroupListRow row, Rectangle bounds, bool selected)
    {
        var baseColor = Ui.ToColor(row.Color) ?? Neutral;
        var fill = row.IsChild && row.Color is not null ? Blend(baseColor, Color.White, 0.5) : baseColor;
        using (var brush = new SolidBrush(fill))
        {
            g.FillRectangle(brush, bounds);
        }

        if (row.IsChild)
        {
            using var pen = new Pen(Color.FromArgb(16, 0, 0, 0));
            g.DrawLine(pen, bounds.Left, bounds.Top, bounds.Right, bounds.Top);
        }

        var text = !row.IsChild && row.Color is not null && HostColors.PrefersWhiteText(row.Color) ? Color.White : Dark;
        var x = bounds.Left + S(row.IsChild ? 30 : 12);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

        TextRenderer.DrawText(g, row.Collapsed ? "▸" : "▾", Font, new Rectangle(x, bounds.Top, S(14), bounds.Height), text, flags);
        x += S(18);

        var nameFont = row.IsChild ? _smallBold! : _bold!;
        var nameWidth = Math.Min(TextWidth(g, row.Name, nameFont), Math.Max(0, bounds.Right - x - S(120)));
        TextRenderer.DrawText(g, row.Name, nameFont, new Rectangle(x, bounds.Top, nameWidth, bounds.Height), text, flags);
        x += nameWidth + S(8);

        var count = $"{row.Count} 台";
        var countWidth = TextWidth(g, count, Font);
        TextRenderer.DrawText(g, count, Font, new Rectangle(x, bounds.Top, countWidth, bounds.Height), text, flags);
        x += countWidth + S(8);

        if (row.InheritsColor)
        {
            TextRenderer.DrawText(g, "(色は親から)", _small!, new Rectangle(x, bounds.Top, Math.Max(0, bounds.Right - x), bounds.Height), text, flags);
        }

        if (selected)
        {
            DrawSelection(g, bounds);
        }
    }

    private void DrawHost(Graphics g, int index, HostItemRow row, Rectangle bounds, bool selected)
    {
        using (var back = new SolidBrush(selected ? SelectedBack : Color.White))
        {
            g.FillRectangle(back, bounds);
        }

        using (var line = new Pen(RowLine))
        {
            g.DrawLine(line, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
        }

        if (Ui.ToColor(row.LineColor) is { } lineColor)
        {
            using var brush = new SolidBrush(lineColor);
            g.FillRectangle(brush, bounds.Left, bounds.Top, S(5), bounds.Height);
        }

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        var host = row.Host;
        var gap = ColumnGap;
        var x = bounds.Left + FirstColumnLeft;

        // 名前 (+ 同じ接続先がほかにもあれば、ユーザーの札)
        var nameCol = S(Columns.NameWidth);
        var userChip = 0;
        var user = host.UserName.Length > 0 ? host.UserName : "(ユーザーなし)";
        if (row.ShowUser)
        {
            userChip = Math.Min(TextWidth(g, user, _small!) + S(22), nameCol - S(40));
        }

        // お気に入りの星は、名前 (とユーザーの札) のすぐ後ろ
        var star = host.Favorite ? S(12) : 0;
        var nameMax = nameCol - (userChip > 0 ? userChip + S(6) : 0) - (star > 0 ? star + S(6) : 0);
        var nameWidth = Math.Min(TextWidth(g, host.Title, _bold!), nameMax);
        TextRenderer.DrawText(g, host.Title, _bold!, new Rectangle(x, bounds.Top, nameWidth, bounds.Height), Dark, flags);
        if (userChip > 0)
        {
            var chip = new Rectangle(x + nameWidth + S(6), bounds.Top + ((bounds.Height - S(18)) / 2), userChip, S(18));
            FillRound(g, chip, S(4), Color.FromArgb(0xEF, 0xEE, 0xEA), Color.FromArgb(0xDA, 0xD8, 0xD2), dashed: false);
            DrawPerson(g, new Rectangle(chip.X + S(5), chip.Y + ((chip.Height - S(10)) / 2), S(10), S(10)));
            TextRenderer.DrawText(g, user, _small!, new Rectangle(chip.X + S(17), chip.Y, chip.Width - S(21), chip.Height), Address, flags);
        }

        if (star > 0)
        {
            var left = x + nameWidth + S(6) + (userChip > 0 ? userChip + S(6) : 0);
            StarIcon.Draw(g, new RectangleF(left, bounds.Top + ((bounds.Height - star) / 2f), star, star), filled: true);
        }

        x += nameCol + gap;

        // タグ (入るぶんだけ。残りは「+2」で、乗せると出る)
        var tagWidth = S(Columns.TagsWidth);
        DrawTags(g, index, row.Tags, new Rectangle(x, bounds.Top, tagWidth, bounds.Height));
        x += tagWidth + gap;

        // 接続先 (ポートを変えたときだけ「:13389」の札)
        var addrCol = S(Columns.AddressWidth);
        var pill = 0;
        var portText = $":{host.Port}";
        if (host.Port != 3389)
        {
            pill = TextWidth(g, portText, _monoSmallBold!) + S(8);
        }

        var hostWidth = Math.Min(TextWidth(g, host.HostName, _mono!), addrCol - (pill > 0 ? pill + S(4) : 0));
        TextRenderer.DrawText(g, host.HostName, _mono!, new Rectangle(x, bounds.Top, hostWidth, bounds.Height), Address, flags);
        if (pill > 0)
        {
            var r = new Rectangle(x + hostWidth + S(4), bounds.Top + ((bounds.Height - S(16)) / 2), pill, S(16));
            FillRound(g, r, S(4), Color.FromArgb(0xFF, 0xF1, 0xCC), Color.FromArgb(0xE8, 0xCF, 0x8A), dashed: false);
            TextRenderer.DrawText(g, portText, _monoSmallBold!, r, Color.FromArgb(0x6B, 0x4A, 0x00), flags | TextFormatFlags.HorizontalCenter);
        }

        x += addrCol + gap;

        // メモの 1 行目 (全文は右の詳細に出る)
        var connCol = S(52);
        var memoWidth = Math.Max(0, bounds.Right - S(10) - connCol - gap - x);
        TextRenderer.DrawText(g, FirstLine(host.Notes), Font, new Rectangle(x, bounds.Top, memoWidth, bounds.Height), Muted, flags);

        if (row.Connected)
        {
            var text = "接続中";
            var w = TextWidth(g, text, _smallBold!) + S(12);
            var r = new Rectangle(bounds.Right - S(10) - connCol, bounds.Top + ((bounds.Height - S(16)) / 2), Math.Min(w, connCol), S(16));
            FillRound(g, r, S(8), Color.FromArgb(0xDD, 0xF3, 0xE4), Color.FromArgb(0xDD, 0xF3, 0xE4), dashed: false);
            TextRenderer.DrawText(g, text, _smallBold!, r, Color.FromArgb(0x1B, 0x6B, 0x35), flags | TextFormatFlags.HorizontalCenter);
        }

        if (selected)
        {
            DrawSelection(g, bounds);
        }
    }

    private void DrawTags(Graphics g, int index, IReadOnlyList<(string Name, string? Color)> tags, Rectangle area)
    {
        _more.Remove(index);
        if (tags.Count == 0)
        {
            return;
        }

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        int ChipWidth(string text, Font font) => TextWidth(g, text, font) + S(14);
        Font FontOf((string Name, string? Color) t) => t.Color is null ? _small! : _smallBold!;

        var gap = S(4);
        var height = S(18);
        var top = area.Top + ((area.Height - height) / 2);
        var x = area.Left;
        var used = 0;
        var shown = 0;
        for (var i = 0; i < tags.Count; i++)
        {
            var width = ChipWidth(tags[i].Name, FontOf(tags[i]));
            var rest = tags.Count - i - 1;
            var reserve = rest > 0 ? gap + ChipWidth($"+{rest}", _small!) : 0;
            var next = used + (used > 0 ? gap : 0) + width;
            if (i > 0 && next + reserve > area.Width)
            {
                break;
            }

            if (i == 0)
            {
                width = Math.Min(width, Math.Max(S(30), area.Width - reserve));
            }

            x = area.Left + used + (used > 0 ? gap : 0);
            DrawTag(g, new Rectangle(x, top, width, height), tags[i], FontOf(tags[i]), flags);
            used = x - area.Left + width;
            shown++;
        }

        if (shown < tags.Count)
        {
            var text = $"+{tags.Count - shown}";
            var r = new Rectangle(area.Left + used + gap, top, ChipWidth(text, _small!) - S(4), height);
            FillRound(g, r, S(9), Color.White, Color.FromArgb(0xBD, 0xBB, 0xB5), dashed: true);
            TextRenderer.DrawText(g, text, _small!, r, Muted, flags | TextFormatFlags.HorizontalCenter);
            _more[index] = (r, string.Join("・", tags.Skip(shown).Select(t => t.Name)));
        }
    }

    /// <summary>タグの札。色つきは色の上に太字、色なしは灰色。</summary>
    internal static void DrawTag(Graphics g, Rectangle r, (string Name, string? Color) tag, Font font, TextFormatFlags flags)
    {
        var radius = r.Height / 2;
        if (Ui.ToColor(tag.Color) is { } color)
        {
            FillRound(g, r, radius, color, color, dashed: false);
            TextRenderer.DrawText(g, tag.Name, font, Rectangle.Inflate(r, -(r.Height / 3), 0), Ui.TextOn(tag.Color), flags | TextFormatFlags.HorizontalCenter);
        }
        else
        {
            FillRound(g, r, radius, Color.FromArgb(0xF4, 0xF3, 0xEF), Color.FromArgb(0xD6, 0xD4, 0xCE), dashed: false);
            TextRenderer.DrawText(g, tag.Name, font, Rectangle.Inflate(r, -(r.Height / 3), 0), Address, flags | TextFormatFlags.HorizontalCenter);
        }
    }

    internal static void FillRound(Graphics g, Rectangle r, int radius, Color fill, Color border, bool dashed)
    {
        if (r.Width <= 1 || r.Height <= 1)
        {
            return;
        }

        var d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        using var path = new GraphicsPath();
        var rect = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();

        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(fill))
        {
            g.FillPath(brush, path);
        }

        using (var pen = new Pen(border) { DashStyle = dashed ? DashStyle.Dash : DashStyle.Solid })
        {
            g.DrawPath(pen, path);
        }

        g.SmoothingMode = mode;
    }

    private void DrawSelection(Graphics g, Rectangle bounds)
    {
        using var pen = new Pen(SelectedLine);
        g.DrawRectangle(pen, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
    }

    /// <summary>人の形 (ユーザーの札の印)。</summary>
    private static void DrawPerson(Graphics g, Rectangle r)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(0x44, 0x44, 0x44), Math.Max(1f, r.Width / 9f));
        var head = r.Width * 0.38f;
        g.DrawEllipse(pen, r.X + ((r.Width - head) / 2), r.Y, head, head);
        g.DrawArc(pen, r.X + (r.Width * 0.1f), r.Y + (r.Height * 0.55f), r.Width * 0.8f, r.Height * 0.8f, 180, 180);
        g.SmoothingMode = mode;
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)((a.R * (1 - t)) + (b.R * t)),
        (int)((a.G * (1 - t)) + (b.G * t)),
        (int)((a.B * (1 - t)) + (b.B * t)));

    /// <summary>メモの 1 行目。続きがあれば「…」。</summary>
    internal static string FirstLine(string? notes)
    {
        if (string.IsNullOrEmpty(notes))
        {
            return "";
        }

        var lines = notes.Split(["\r\n", "\n"], StringSplitOptions.None);
        return lines.Length > 1 ? lines[0] + " …" : lines[0];
    }

    private void EnsureFonts()
    {
        if (_bold is not null)
        {
            return;
        }

        var size = Font.SizeInPoints;
        _bold = new Font(Font, FontStyle.Bold);
        _small = new Font(Font.FontFamily, size * 0.9f, FontStyle.Regular);
        _smallBold = new Font(Font.FontFamily, size * 0.9f, FontStyle.Bold);
        _mono = new Font("Consolas", size, FontStyle.Regular);
        _monoSmallBold = new Font("Consolas", size * 0.9f, FontStyle.Bold);
    }

    private void DisposeFonts()
    {
        _bold?.Dispose();
        _small?.Dispose();
        _smallBold?.Dispose();
        _mono?.Dispose();
        _monoSmallBold?.Dispose();
        _bold = _small = _smallBold = _mono = _monoSmallBold = null;
    }
}
