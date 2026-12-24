using HowdyRdp.Core.Commands;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>コマンド入力欄に要るもの。ホスト一覧 (<see cref="MainForm"/>) が渡す。</summary>
internal sealed class CommandBarSource
{
    /// <summary>今のホストとタブ。</summary>
    public required Func<CommandContext> Context { get; init; }

    /// <summary>ホストの線の色 (行の前の四角)。</summary>
    public required Func<HostEntry, string?> LineColorOf { get; init; }

    /// <summary>実行する。今はできないなら、そのわけ (入力欄は開いたままにする)。</summary>
    public required Func<CommandAction, string?> Run { get; init; }

    /// <summary>ホストの右クリックのメニューを、画面のその位置に出す。</summary>
    public required Action<HostEntry, Point> ShowHostMenu { get; init; }
}

/// <summary>
/// コマンド入力欄 (Issue #32)。ショートカットで画面の上のほうに出て、打つたびに候補を絞る。
/// 何が候補になり、Enter で何をするかは <see cref="CommandEngine"/> が決める。ここは出すのとキーを受けるのだけ。
/// ほかのウィンドウに移ると閉じる。
/// </summary>
internal sealed class CommandBarForm : Form
{
    private const int MaxVisibleRows = 9;

    private static readonly Color Ink = Color.FromArgb(0x20, 0x21, 0x24);
    private static readonly Color Muted = Color.FromArgb(0x5B, 0x62, 0x6C);
    private static readonly Color Ghost = Color.FromArgb(0xA9, 0xAF, 0xB7);
    private static readonly Color Blue = Color.FromArgb(0x25, 0x63, 0xA8);
    private static readonly Color Line = Color.FromArgb(0xE3, 0xE6, 0xEA);

    private readonly CommandBarSource _source;
    private readonly IntPtr _previous;
    private readonly InputBox _input = new() { BorderStyle = BorderStyle.None, ImeMode = ImeMode.Off };
    private readonly Label _ghost = new() { AutoSize = false, UseMnemonic = false, ForeColor = Ghost, BackColor = Color.White };
    private readonly HashSet<CommandTarget> _excluded = [];
    private CommandView _view = new([], "");
    private int _selected;
    private int _top;
    private int _hover = -1;

    /// <summary>マウスのボタンを押した行。放すまでに行がずれたら、違うホストに効かないように何もしない。</summary>
    private CommandRow? _pressed;

    /// <summary>サインアウトの確かめを出しているとき、その中身。</summary>
    private CommandAction? _ask;
    private string _question = "";
    private Rectangle _askButton;

    /// <summary>今は実行できないわけ (次に何か打つまで下に出す)。</summary>
    private string? _message;
    private bool _closing;
    private Font _font = DefaultFont;
    private Font _bold = DefaultFont;
    private Font _small = DefaultFont;

    /// <summary>自分で作ったフォント (拡大率が変わったら作り直して、前のものを捨てる)。</summary>
    private List<Font> _fonts = [];

    public CommandBarForm(CommandBarSource source, string text)
    {
        _source = source;
        _previous = ForegroundWindow.Current;

        Text = $"{Ui.AppName} - コマンド";
        Ui.SetAppIcon(this);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.White;

        // 作る前に場所を決めておくと、その画面の拡大率で作られる
        Bounds = new Rectangle(Screen.FromPoint(Cursor.Position).WorkingArea.Location, new Size(640, 200));

        _input.AccessibleName = "コマンドかホスト名";
        _input.Text = text;
        _input.SelectionStart = text.Length;
        _input.TextChanged += (_, _) => OnTyped();
        _input.CompositionChanged += (_, _) => PlaceGhost();
        _ghost.Click += (_, _) => _input.Focus();
        Controls.Add(_ghost);
        Controls.Add(_input);
        _ghost.BringToFront();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CsDropShadow = 0x00020000;
            var p = base.CreateParams;
            p.ClassStyle |= CsDropShadow;
            return p;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowFrame.RoundCorners(this);
        MakeFonts();
        Evaluate();
        ArrangeAll();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        MakeFonts();
        ArrangeAll();
    }

    /// <summary>ホストやタブの状態が変わったので、候補を作り直す。選んでいた行がなくなったら、何も選んでいない状態にする。</summary>
    public void Reload()
    {
        if (_closing || IsDisposed)
        {
            return;
        }

        var before = SelectedRow;
        _ask = null;
        Evaluate();
        _selected = before is null ? -1 : _view.Rows.ToList().FindIndex(r => r.IsSameRow(before));
        ArrangeAll();
    }

    /// <summary>閉じて、出す前に使っていたウィンドウに戻る。</summary>
    public void Cancel()
    {
        ForegroundWindow.Restore(_previous);
        CloseBar();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!_closing && IsHandleCreated)
        {
            BeginInvoke(CloseBar);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _fonts.ForEach(f => f.Dispose());
            _fonts = [];
        }
    }

    private void CloseBar()
    {
        if (!_closing && !IsDisposed)
        {
            _closing = true;
            Close();
        }
    }

    private CommandRow? SelectedRow => _selected >= 0 && _selected < _view.Rows.Count ? _view.Rows[_selected] : null;

    private int S(int value) => (int)Math.Round(value * DeviceDpi / 96f);

    private int RowHeight => S(36);

    private int InputHeight => S(48);

    private int FooterHeight => S(28);

    private int RowsTop => InputHeight + S(5);

    private int VisibleRows => Math.Min(MaxVisibleRows, _view.Rows.Count);

    private void MakeFonts()
    {
        var old = _fonts;
        var family = SystemFonts.MessageBoxFont!.FontFamily;
        _font = new Font(family, S(14), GraphicsUnit.Pixel);
        _bold = new Font(family, S(14), FontStyle.Bold, GraphicsUnit.Pixel);
        _small = new Font(family, S(12), GraphicsUnit.Pixel);
        var large = new Font(family, S(18), GraphicsUnit.Pixel);
        _input.Font = large;
        _ghost.Font = large;
        _fonts = [_font, _bold, _small, large];
        old.ForEach(f => f.Dispose());
    }

    private void OnTyped()
    {
        _excluded.Clear();
        _ask = null;
        _message = null;
        _selected = 0;
        _top = 0;
        _hover = -1;
        Evaluate();
        ArrangeAll();
    }

    private void Evaluate() => _view = CommandEngine.Evaluate(_input.Text, _source.Context(), _excluded);

    /// <summary>行の数に合わせて大きさと場所を決め、描き直す。</summary>
    private void ArrangeAll()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        KeepSelectedVisible();
        var area = Screen.FromControl(this).WorkingArea;
        var width = Math.Min(S(640), area.Width - S(20));
        var height = InputHeight + FooterHeight + S(2) + (VisibleRows > 0 ? (VisibleRows * RowHeight) + S(10) : 0) + (_ask is null ? 0 : AskHeight(width));
        Bounds = new Rectangle(area.Left + ((area.Width - width) / 2), area.Top + (area.Height / 6), width, height);

        _input.Bounds = new Rectangle(S(40), (InputHeight - _input.PreferredHeight) / 2, width - S(58), _input.PreferredHeight);
        PlaceGhost();
        Invalidate();
    }

    private void KeepSelectedVisible()
    {
        if (_selected >= 0 && _selected < _top)
        {
            _top = _selected;
        }
        else if (_selected >= _top + MaxVisibleRows)
        {
            _top = _selected - MaxVisibleRows + 1;
        }

        _top = Math.Clamp(_top, 0, Math.Max(0, _view.Rows.Count - MaxVisibleRows));
    }

    /// <summary>Tab で補える続きを、打った文字のすぐ後ろに薄く出す。何も打っていなければ、打つものの例を出す。</summary>
    private void PlaceGhost()
    {
        var text = _input.Text;
        var fill = _view.Multi ? _view.Fill : SelectedRow?.Fill;
        var rest = text.Length == 0 ? "コマンドかホスト名 (例: connect web01)"
            : fill is not null && fill.Length > text.Length && fill.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? fill[text.Length..] : "";
        var left = _input.Left + TextRenderer.MeasureText(text, _input.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + S(2);

        // 日本語を変換している間は、変換中の文字に重なるので出さない
        _ghost.Visible = rest.Length > 0 && !_input.IsComposing && left < _input.Right - S(20);
        _ghost.Text = rest;
        _ghost.Bounds = new Rectangle(left, _input.Top, Math.Max(1, _input.Right - left), _input.Height);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // 押しっぱなしの繰り返しでは実行しない (サインアウトの確かめを飛ばしてしまわないため)
        var repeated = (msg.LParam.ToInt64() & (1L << 30)) != 0;
        switch (keyData)
        {
            case Keys.Escape when _ask is not null:
                _ask = null;
                ArrangeAll();
                return true;
            case Keys.Escape:
                Cancel();
                return true;
            case Keys.Enter:
                if (!repeated)
                {
                    Submit();
                }

                return true;
            case Keys.Control | Keys.Enter:
                if (!repeated)
                {
                    if (_ask is { } ask)
                    {
                        Run(ask);
                    }
                    else
                    {
                        Submit();
                    }
                }

                return true;
            case Keys.Down:
                MoveSelection(1);
                return true;
            case Keys.Up:
                MoveSelection(-1);
                return true;
            case Keys.Tab:
                Complete();
                return true;
            case Keys.Shift | Keys.Tab:
                return true;
            case Keys.Delete when _view.Multi && _input.SelectionLength == 0 && _input.SelectionStart == _input.TextLength:
                // 押しっぱなしで、外したり戻したりを繰り返さない
                if (!repeated)
                {
                    ToggleExcluded(_selected);
                }

                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void MoveSelection(int step)
    {
        var count = _view.Rows.Count;
        if (count == 0)
        {
            return;
        }

        _selected = _selected < 0 ? (step > 0 ? 0 : count - 1) : (_selected + step + count) % count;
        _ask = null;
        _message = null;
        ArrangeAll();
    }

    private void Complete()
    {
        var fill = _view.Multi ? _view.Fill : SelectedRow?.Fill;
        if (!string.IsNullOrEmpty(fill) && fill != _input.Text)
        {
            SetText(fill);
        }
    }

    private void SetText(string text)
    {
        _input.Text = text;
        _input.SelectionStart = text.Length;
    }

    private void Submit()
    {
        if (_ask is not null)
        {
            // 確かめを出している間の Enter では実行しない (Ctrl + Enter か、ボタン)
            return;
        }

        var row = SelectedRow;
        var action = _view.Multi ? _view.Action : row?.Action;
        if (action is null)
        {
            if (!_view.Multi && row is { Disabled: false })
            {
                Complete();
            }

            return;
        }

        if (action.Kind == CommandKind.SignOut)
        {
            _ask = action;
            _question = CommandEngine.SignOutQuestion(action, _source.Context());
            ArrangeAll();
            return;
        }

        Run(action);
    }

    private void Run(CommandAction action)
    {
        _message = _source.Run(action);
        if (_message is null)
        {
            // 切断とサインアウトのあとは、出す前に使っていたウィンドウに戻る (ほかは、相手のウィンドウが前に出ている)
            if (action.Kind is CommandKind.Disconnect or CommandKind.SignOut)
            {
                ForegroundWindow.Restore(_previous);
            }

            CloseBar();
            return;
        }

        _ask = null;
        ArrangeAll();
    }

    private void ToggleExcluded(int index)
    {
        if (index < 0 || index >= _view.Rows.Count || _view.Rows[index].Target is not { } target)
        {
            return;
        }

        if (!_excluded.Remove(target))
        {
            _excluded.Add(target);
        }

        _ask = null;
        Evaluate();
        ArrangeAll();
    }

    private int RowAt(Point p)
    {
        if (p.Y < RowsTop || p.Y >= RowsTop + (VisibleRows * RowHeight))
        {
            return -1;
        }

        return _top + ((p.Y - RowsTop) / RowHeight);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hover = RowAt(e.Location);
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }

        Cursor = hover >= 0 || (_ask is not null && _askButton.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _top = Math.Clamp(_top - Math.Sign(e.Delta), 0, Math.Max(0, _view.Rows.Count - MaxVisibleRows));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var index = RowAt(e.Location);
        _pressed = index >= 0 ? _view.Rows[index] : null;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var pressed = _pressed;
        _pressed = null;
        if (_ask is { } ask && _askButton.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Left)
            {
                Run(ask);
            }

            return;
        }

        var index = RowAt(e.Location);
        if (index < 0 || pressed is null || !_view.Rows[index].IsSameRow(pressed))
        {
            return;
        }

        if (e.Button == MouseButtons.Right)
        {
            if (_view.Rows[index].Host is { } host)
            {
                _selected = index;
                Invalidate();
                _source.ShowHostMenu(host, PointToScreen(e.Location));
            }

            return;
        }

        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        _selected = index;
        _ask = null;
        if (_view.Multi)
        {
            ToggleExcluded(index);
        }
        else
        {
            Submit();
        }

        if (!_closing)
        {
            ArrangeAll();
            _input.Focus();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.White);

        // 入力欄の前の印 (>)
        var mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var pen = new Pen(Blue, S(2)))
        {
            var x = S(18);
            var y = InputHeight / 2;
            g.DrawLines(pen, [new Point(x, y - S(6)), new Point(x + S(6), y), new Point(x, y + S(6))]);
        }

        g.SmoothingMode = mode;
        using (var pen = new Pen(Line))
        {
            g.DrawLine(pen, 0, InputHeight, Width, InputHeight);
        }

        for (var i = 0; i < VisibleRows; i++)
        {
            DrawRow(g, _top + i, new Rectangle(S(6), RowsTop + (i * RowHeight), Width - S(12), RowHeight));
        }

        DrawScrollMark(g);
        if (_ask is not null)
        {
            DrawAsk(g);
        }

        DrawFooter(g);
        using var border = new Pen(Color.FromArgb(0x9A, 0xA7, 0xB8));
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    /// <summary>出しきれない行があるとき、右端に今の位置を出す (まとめて選んだ相手が、ほかにもあると分かるように)。</summary>
    private void DrawScrollMark(Graphics g)
    {
        var count = _view.Rows.Count;
        if (count <= MaxVisibleRows)
        {
            return;
        }

        var track = VisibleRows * RowHeight;
        var mark = Math.Max(S(20), track * MaxVisibleRows / count);
        var top = RowsTop + ((track - mark) * _top / (count - MaxVisibleRows));
        var color = Color.FromArgb(0xB4, 0xBB, 0xC4);
        HostListBox.FillRound(g, new Rectangle(Width - S(6), top, S(4), mark), S(2), color, color, dashed: false);
    }

    private void DrawRow(Graphics g, int index, Rectangle r)
    {
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        var row = _view.Rows[index];
        if (index == _selected)
        {
            var back = Color.FromArgb(0xE6, 0xEE, 0xF9);
            HostListBox.FillRound(g, Rectangle.Inflate(r, 0, -S(1)), S(5), back, back, dashed: false);
            using var brush = new SolidBrush(Blue);
            g.FillRectangle(brush, r.Left, r.Top + S(9), S(3), r.Height - S(18));
        }
        else if (index == _hover)
        {
            var back = Color.FromArgb(0xF3, 0xF5, 0xF7);
            HostListBox.FillRound(g, Rectangle.Inflate(r, 0, -S(1)), S(5), back, back, dashed: false);
        }

        var x = r.Left + S(14);
        var mid = r.Top + (r.Height / 2);
        if (row.Checked is { } check)
        {
            DrawCheck(g, new Rectangle(x, mid - S(7), S(14), S(14)), check);
            x += S(24);
        }

        if (row.Host is { } host)
        {
            var size = S(10);
            var color = Ui.ToColor(_source.LineColorOf(host));
            HostListBox.FillRound(g, new Rectangle(x, mid - (size / 2), size, size), S(2), color ?? Color.White, color ?? Color.FromArgb(0xBD, 0xBD, 0xBD), dashed: false);
            x += S(18);
        }

        var note = TextRenderer.MeasureText(g, row.Note, _small, r.Size, flags).Width;
        var right = r.Right - S(12);
        TextRenderer.DrawText(g, row.Note, _small, new Rectangle(right - note, r.Top, note, r.Height), Muted, flags);

        var ink = row.Disabled || row.Checked == false ? Muted : Ink;
        var limit = right - note - S(12);
        foreach (var (text, bold) in Pieces(row.Text, _view.Hit))
        {
            var font = bold ? _bold : _font;
            var rect = new Rectangle(x, r.Top, Math.Max(0, limit - x), r.Height);
            TextRenderer.DrawText(g, text, font, rect, ink, flags | TextFormatFlags.EndEllipsis);
            x += TextRenderer.MeasureText(g, text, font, r.Size, flags).Width;
        }

        if (row.User is { } user)
        {
            x += S(8);
            TextRenderer.DrawText(g, user, _small, new Rectangle(x, r.Top, Math.Max(0, limit - x), r.Height), Muted, flags | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>名前を、当たっているところ (太字) とそれ以外に分ける。</summary>
    private static IEnumerable<(string Text, bool Bold)> Pieces(string text, string hit)
    {
        var at = hit.Length == 0 ? -1 : text.LastIndexOf(hit, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return [(text, false)];
        }

        return new[] { (text[..at], false), (text.Substring(at, hit.Length), true), (text[(at + hit.Length)..], false) }.Where(p => p.Item1.Length > 0);
    }

    private void DrawCheck(Graphics g, Rectangle r, bool check)
    {
        var fill = check ? Color.FromArgb(0x00, 0x5F, 0xB8) : Color.White;
        HostListBox.FillRound(g, r, S(3), fill, check ? fill : Color.FromArgb(0x8A, 0x8A, 0x8A), dashed: false);
        if (check)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.White, S(16) / 10f);
            g.DrawLines(pen, [new PointF(r.Left + S(3), r.Top + S(7)), new PointF(r.Left + S(6), r.Top + S(10)), new PointF(r.Left + S(11), r.Top + S(4))]);
            g.SmoothingMode = mode;
        }
    }

    private const TextFormatFlags AskFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    private Size AskTextSize(int width) =>
        TextRenderer.MeasureText(_question, _small, new Size(width - S(48), int.MaxValue), AskFlags);

    private int AskHeight(int width) => AskTextSize(width).Height + S(58);

    /// <summary>サインアウトの確かめ。Ctrl + Enter かボタンで実行、Esc でやめる。</summary>
    private void DrawAsk(Graphics g)
    {
        var height = AskHeight(Width);
        var box = new Rectangle(S(12), Height - FooterHeight - height, Width - S(24), height - S(8));
        HostListBox.FillRound(g, box, S(6), Color.FromArgb(0xFF, 0xF6, 0xE5), Color.FromArgb(0xE8, 0xCF, 0x8A), dashed: false);
        var text = AskTextSize(Width);
        TextRenderer.DrawText(g, _question, _small, new Rectangle(box.Left + S(12), box.Top + S(9), box.Width - S(24), text.Height + S(2)), Ink, AskFlags);

        _askButton = new Rectangle(box.Left + S(12), box.Bottom - S(34), S(120), S(26));
        HostListBox.FillRound(g, _askButton, S(4), Color.White, Color.FromArgb(0xB9, 0x85, 0x00), dashed: false);
        TextRenderer.DrawText(g, "サインアウトする", _small, _askButton, Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        var hint = new Rectangle(_askButton.Right + S(12), _askButton.Top, box.Right - _askButton.Right - S(24), _askButton.Height);
        TextRenderer.DrawText(g, "実行: Ctrl + Enter　やめる: Esc", _small, hint, Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void DrawFooter(Graphics g)
    {
        var r = new Rectangle(1, Height - FooterHeight, Width - 2, FooterHeight - 1);
        using (var brush = new SolidBrush(Color.FromArgb(0xF5, 0xF6, 0xF8)))
        {
            g.FillRectangle(brush, r);
        }

        var rowText = _view.Multi ? null : SelectedRow?.Footer;
        var text = _message ?? (string.IsNullOrEmpty(rowText) ? _view.Footer : rowText);
        var color = _message is null ? Muted : Color.Firebrick;
        TextRenderer.DrawText(g, text, _small, new Rectangle(r.Left + S(16), r.Top, r.Width - S(32), r.Height), color, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    /// <summary>日本語を変換している間かどうかが分かるテキスト ボックス。</summary>
    private sealed class InputBox : TextBox
    {
        public event EventHandler? CompositionChanged;

        public bool IsComposing { get; private set; }

        protected override void WndProc(ref Message m)
        {
            const int WmImeStartComposition = 0x010D;
            const int WmImeEndComposition = 0x010E;
            base.WndProc(ref m);
            if (m.Msg is WmImeStartComposition or WmImeEndComposition)
            {
                IsComposing = m.Msg == WmImeStartComposition;
                CompositionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
