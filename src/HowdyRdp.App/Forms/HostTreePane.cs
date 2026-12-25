using System.Drawing.Drawing2D;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// 接続中のウィンドウの左に出す、接続先のツリーに要るもの。ホスト一覧 (<see cref="MainForm"/>) が渡す。
/// </summary>
internal sealed class SessionTreeSource
{
    /// <summary>ツリーの行を作る (たたんでいるグループを渡す)。</summary>
    public required Func<IReadOnlySet<Guid>, IReadOnlyList<HostTreeRow>> Build { get; init; }

    /// <summary>ホストの線の色 (行の前の四角)。</summary>
    public required Func<HostEntry, string?> LineColorOf { get; init; }

    /// <summary>グループの色 (子で色がなければ親の色)。</summary>
    public required Func<HostGroup, string?> ColorOfGroup { get; init; }

    /// <summary>接続する。アプリを渡すとアプリだけ接続でそのアプリを開く。appOnly だけならアプリを選ばずにアプリだけ接続。</summary>
    public required Func<HostEntry, RemoteAppEntry?, bool, Task> Connect { get; init; }

    /// <summary>管理用セッションで接続する。</summary>
    public required Func<HostEntry, Task> ConnectAdmin { get; init; }

    /// <summary>お気に入りに入れる・外す。</summary>
    public required Action<HostEntry, bool> SetFavorite { get; init; }

    /// <summary>開いているセッションの一覧を出す (コマンドの list session と同じ)。</summary>
    public required Action ShowSessions { get; init; }

    /// <summary>開いているかと幅 (全体で 1 つ)。</summary>
    public required Func<SessionTreeLayout> Layout { get; init; }

    /// <summary>開閉や幅を変えたら保存する。</summary>
    public required Action<SessionTreeLayout> SaveLayout { get; init; }
}

/// <summary>
/// 接続中のウィンドウの左の欄。グループ 2 段とホストを、tree コマンドのように線でつないで並べる。お気に入りはいちばん上にもまとめる。
/// ダブルクリック (か Enter) で接続し、接続中ならそのタブへ切り替える。右クリックのメニューは <see cref="HostMenu"/>。
/// 右上の « でたたみ、たたんだ細い帯の » で開く。欄の右の境目をドラッグすると幅が変わる。
/// 欄はリモートの画面の横に並ぶので、開け閉めや幅を変えると、リモートの解像度もそれに合わせて変わる。
/// </summary>
internal sealed class HostTreePane : Panel
{
    private const int FoldedWidth = 28;

    private static readonly Color Back = Color.FromArgb(0xFB, 0xFB, 0xFA);
    private static readonly Color HeaderBack = Color.FromArgb(0xF3, 0xF2, 0xEF);
    private static readonly Color Border = Color.FromArgb(0xDD, 0xDB, 0xD5);
    private static readonly Color Muted = Color.FromArgb(0x6B, 0x72, 0x80);

    private readonly SessionWindows _windows;
    private readonly Func<Guid?> _current;
    private readonly Control _header;
    private readonly Label _footer;
    private readonly Panel _body;
    private readonly TreeCanvas _canvas;
    private readonly Control _splitter;
    private readonly FoldedStrip _folded;
    private readonly ToolTip _tip = new();
    private bool _open = true;
    private int _width = SessionTreeLayout.DefaultWidth;

    /// <param name="windows">セッションのウィンドウ (接続中のホストと、ツリーの中身の出どころ)。</param>
    /// <param name="current">今見ているタブのホスト。</param>
    public HostTreePane(SessionWindows windows, Func<Guid?> current)
    {
        _windows = windows;
        _current = current;
        Dock = DockStyle.Left;
        BackColor = Back;
        DoubleBuffered = true;

        _canvas = new TreeCanvas(this);
        _body = new NoJumpPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Back };
        _body.Controls.Add(_canvas);

        // 縦のスクロール バーが出入りすると、大きさは同じで中の幅だけ変わる
        _body.ClientSizeChanged += (_, _) => _canvas.Relayout();

        _header = new HeaderBar(this) { Dock = DockStyle.Top };
        _footer = new Label
        {
            Dock = DockStyle.Bottom,
            AutoSize = false,
            ForeColor = Muted,
            BackColor = Back,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "ダブルクリックで接続　● 接続中",
            UseMnemonic = false,
        };
        _footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(0xE6, 0xE6, 0xE6));
            e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };
        _splitter = new SplitterGrip(this) { Dock = DockStyle.Right };
        _folded = new FoldedStrip(this) { Dock = DockStyle.Fill, Visible = false };

        // 先に足したものほど後で配置される (Fill を最初に足して、残りの場所を使わせる)
        Controls.Add(_body);
        Controls.Add(_folded);
        Controls.Add(_footer);
        Controls.Add(_header);
        Controls.Add(_splitter);

        ApplyLayout(_windows.Tree?.Layout() ?? new SessionTreeLayout(), save: false);
        DpiChangedAfterParent += (_, _) => ApplyLayout(new SessionTreeLayout { Open = _open, Width = _width }, save: false);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // 作った時点では画面の拡大率がまだ分からないので、ウィンドウに入ってから幅を決め直す
        ApplyLayout(new SessionTreeLayout { Open = _open, Width = _width }, save: false);
    }

    /// <summary>今の幅 (ピクセル)。ウィンドウの最初の大きさを決めるときに使う。</summary>
    public int CurrentWidth => Width;

    private int S(int value) => (int)Math.Round(value * DeviceDpi / 96f);

    /// <summary>開閉と幅を合わせる。save なら、全体の設定に残し、ほかのウィンドウのツリーにも合わせる。</summary>
    public void ApplyLayout(SessionTreeLayout layout, bool save)
    {
        layout = layout.Clone().Normalize();
        _open = layout.Open;
        _width = layout.Width;
        _header.Height = S(30);
        _footer.Height = S(24);
        _footer.Padding = new Padding(S(8), 0, 0, 0);
        _splitter.Width = S(5);

        SuspendLayout();
        _body.Visible = _open;
        _header.Visible = _open;
        _footer.Visible = _open;
        _splitter.Visible = _open;
        _folded.Visible = !_open;
        Width = _open ? S(_width) : S(FoldedWidth);
        ResumeLayout(true);
        RefreshTree();

        if (save && _windows.Tree is { } tree)
        {
            tree.SaveLayout(layout);
            _windows.ApplyTreeLayout(layout, except: this);
        }
    }

    /// <summary>中身 (グループ・ホスト・接続中・今のタブ) を作り直す。</summary>
    public void RefreshTree()
    {
        _canvas.SetRows(_windows.Tree?.Build(_windows.TreeCollapsed) ?? []);
        _canvas.Relayout();
        _canvas.Invalidate();
        _header.Invalidate();
        _folded.Invalidate();
    }

    private void Toggle() => ApplyLayout(new SessionTreeLayout { Open = !_open, Width = _width }, save: true);

    private HashSet<Guid> ConnectedHosts() =>
        _windows.Sessions.Where(s => !s.IsDisposed && s.IsActive).Select(s => s.Host.Id).ToHashSet();

    private void Connect(HostEntry host, RemoteAppEntry? app = null, bool appOnly = false) =>
        Connect(host, tree => tree.Connect(host, app, appOnly));

    private async void Connect(HostEntry host, Func<SessionTreeSource, Task> connect)
    {
        if (_windows.Tree is not { } tree)
        {
            return;
        }

        try
        {
            await connect(tree);
        }
        catch (Exception ex)
        {
            // 接続の流れの中で出なかった失敗 (ふつうは起きない)。黙って消さずに知らせる
            if (!IsDisposed)
            {
                Ui.Error(FindForm(), $"{host.Title} に接続できませんでした。\n{ex.Message}");
            }
        }
    }

    private void ShowHostMenu(HostEntry host, Point screen)
    {
        var menu = new ContextMenuStrip();
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        var bold = new Font(menu.Font, FontStyle.Bold);
        menu.Disposed += (_, _) => bold.Dispose();
        HostMenu.AddItems(
            menu.Items,
            host,
            _windows,
            bold,
            (app, appOnly) => Connect(host, app, appOnly),
            () => Connect(host, tree => tree.ConnectAdmin(host)),
            favorite => _windows.Tree?.SetFavorite(host, favorite),
            action => BeginInvoke(action));
        HostMenu.AddSessionsItem(menu.Items, _windows, () => _windows.Tree?.ShowSessions());
        menu.Show(screen);
    }

    private void ToggleGroup(HostTreeRow row)
    {
        if (row.GroupKey is not { } key)
        {
            return;
        }

        if (!_windows.TreeCollapsed.Remove(key))
        {
            _windows.TreeCollapsed.Add(key);
        }

        _windows.RefreshTrees();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Border);
        e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tip.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Color Blend(Color a, Color b, double t) => SessionOverlay.Blend(a, b, t);

    /// <summary>
    /// 中のツリーにフォーカスが来ても、勝手にいちばん上へ戻らないパネル
    /// (WinForms は、フォーカスを得た部品の左上が見えるようにスクロールしてしまう)。
    /// </summary>
    private sealed class NoJumpPanel : Panel
    {
        protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;
    }

    /// <summary>見出し: 左に「セッション一覧」(開いている数つき)、右に « (たたむ) を置く。</summary>
    private sealed class HeaderBar : Control
    {
        private readonly HostTreePane _pane;
        private Rectangle _hot;

        public HeaderBar(HostTreePane pane)
        {
            _pane = pane;
            DoubleBuffered = true;
            BackColor = HeaderBack;
            Cursor = Cursors.Default;
        }

        private Rectangle ButtonRect => new(Width - _pane.S(30), _pane.S(4), _pane.S(23), Height - _pane.S(9));

        private string SessionsText => $"セッション一覧 {_pane._windows.Sessions.Count()}";

        private Rectangle SessionsRect
        {
            get
            {
                var left = _pane.S(6);
                var text = TextRenderer.MeasureText(SessionsText, Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
                return new(left, _pane.S(4), Math.Min(text + _pane.S(8), ButtonRect.Left - _pane.S(6) - left), Height - _pane.S(9));
            }
        }

        private void DrawButton(Graphics g, Rectangle r, string text)
        {
            HostListBox.FillRound(g, r, _pane.S(4), r == _hot ? Color.FromArgb(0xEE, 0xF3, 0xFA) : Color.White, Color.FromArgb(0xD0, 0xD0, 0xD0), dashed: false);
            TextRenderer.DrawText(g, text, Font, r, Color.FromArgb(0x33, 0x33, 0x33), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var pen = new Pen(Border))
            {
                g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            }

            DrawButton(g, SessionsRect, SessionsText);
            DrawButton(g, ButtonRect, "«");
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var fold = ButtonRect.Contains(e.Location);
            var hot = fold ? ButtonRect : SessionsRect.Contains(e.Location) ? SessionsRect : Rectangle.Empty;
            if (hot != _hot)
            {
                _hot = hot;
                Invalidate();
                _pane._tip.SetToolTip(this, fold ? "たたむ" : hot.IsEmpty ? null : "開いているセッションの一覧を出す");
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = Rectangle.Empty;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (ButtonRect.Contains(e.Location))
            {
                _pane.Toggle();
            }
            else if (SessionsRect.Contains(e.Location))
            {
                _pane._windows.Tree?.ShowSessions();
            }
        }
    }

    /// <summary>欄の右の境目。ドラッグで幅を変える (ダブルクリックで最初の幅に戻す)。</summary>
    private sealed class SplitterGrip : Control
    {
        private readonly HostTreePane _pane;
        private int? _dragFrom;
        private int _startWidth;

        public SplitterGrip(HostTreePane pane)
        {
            _pane = pane;
            Cursor = Cursors.VSplit;
            BackColor = Back;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var pen = new Pen(Border);
            e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragFrom = Cursor.Position.X;
                _startWidth = _pane._width;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragFrom is { } from)
            {
                var delta = (int)Math.Round((Cursor.Position.X - from) * 96f / _pane.DeviceDpi);
                var width = Math.Clamp(_startWidth + delta, SessionTreeLayout.MinWidth, SessionTreeLayout.MaxWidth);
                if (width != _pane._width)
                {
                    _pane._width = width;
                    _pane.Width = _pane.S(width);
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragFrom is not null)
            {
                _dragFrom = null;
                Capture = false;
                _pane.ApplyLayout(new SessionTreeLayout { Open = true, Width = _pane._width }, save: true);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            _pane.ApplyLayout(new SessionTreeLayout { Open = true, Width = SessionTreeLayout.DefaultWidth }, save: true);
        }
    }

    /// <summary>たたんだときの細い帯。» で開く。接続中のホストの色を並べ、押すとそのタブへ。</summary>
    private sealed class FoldedStrip : Control
    {
        private readonly HostTreePane _pane;
        private readonly List<(Rectangle Rect, HostEntry Host)> _chips = [];
        private string? _tipText;

        public FoldedStrip(HostTreePane pane)
        {
            _pane = pane;
            DoubleBuffered = true;
            BackColor = HeaderBack;
        }

        private Rectangle ButtonRect => new(_pane.S(2), _pane.S(4), Width - _pane.S(5), _pane.S(21));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var pen = new Pen(Border))
            {
                g.DrawLine(pen, Width - 1, 0, Width - 1, Height);
            }

            var b = ButtonRect;
            HostListBox.FillRound(g, b, _pane.S(4), Color.White, Color.FromArgb(0xD0, 0xD0, 0xD0), dashed: false);
            TextRenderer.DrawText(g, "»", Font, b, Color.FromArgb(0x33, 0x33, 0x33), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // 接続中のホスト (ツリーの並び)。今のタブは青で囲む
            _chips.Clear();
            var connected = _pane.ConnectedHosts();
            var current = _pane._current();
            var y = b.Bottom + _pane.S(14);
            var size = _pane.S(10);
            foreach (var row in _pane._canvas.AllHostRows().Where(r => connected.Contains(r.Host!.Id)))
            {
                var host = row.Host!;
                var cell = new Rectangle((Width - _pane.S(19)) / 2, y, _pane.S(19), _pane.S(19));
                if (host.Id == current)
                {
                    HostListBox.FillRound(g, cell, _pane.S(4), Color.FromArgb(0xDC, 0xE8, 0xF8), Color.FromArgb(0x25, 0x63, 0xA8), dashed: false);
                }

                var square = new Rectangle(cell.Left + ((cell.Width - size) / 2), cell.Top + ((cell.Height - size) / 2), size, size);
                var color = Ui.ToColor(_pane._windows.Tree?.LineColorOf(host)) ?? Color.FromArgb(0xBD, 0xBD, 0xBD);
                HostListBox.FillRound(g, square, _pane.S(2), color, color, dashed: false);
                _chips.Add((cell, host));
                y += _pane.S(22);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var text = ButtonRect.Contains(e.Location) ? "開く" : _chips.FirstOrDefault(c => c.Rect.Contains(e.Location)).Host?.Title;
            if (text != _tipText)
            {
                _tipText = text;
                _pane._tip.SetToolTip(this, text);
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (ButtonRect.Contains(e.Location))
            {
                _pane.Toggle();
                return;
            }

            // 接続中のホストのタブへ切り替える (デスクトップを先に、なければアプリだけ接続のタブ)
            if (_chips.FirstOrDefault(c => c.Rect.Contains(e.Location)).Host is { } host
                && (_pane._windows.FindSession(host.Id) ?? _pane._windows.FindSession(host.Id, appOnly: true)) is { } session)
            {
                _pane._windows.Activate(session);
            }
        }
    }

    /// <summary>ツリーの本体。行を描き、クリック・ダブルクリック・右クリック・キーを受ける。</summary>
    private sealed class TreeCanvas : Control
    {
        private readonly HostTreePane _pane;
        private int _hover = -1;
        private int _selected = -1;

        // ダブルクリックの 1 回目で押した行 (2 回目が別の行なら接続しない)
        private int _pressed = -1;
        private Font? _bold;
        private Font? _small;

        public TreeCanvas(HostTreePane pane)
        {
            _pane = pane;
            DoubleBuffered = true;
            BackColor = Back;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        [System.ComponentModel.Browsable(false)]
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<HostTreeRow> Rows { get; private set; } = [];

        /// <summary>
        /// 行を入れ直す。お気に入りの出し入れや開け閉めで行の位置が変わるので、選んでいた行と押した行は、同じ行を探して合わせる
        /// (位置のままだと、違うホストに接続してしまう)。なくなっていたら、選んでいない状態にする。
        /// </summary>
        public void SetRows(IReadOnlyList<HostTreeRow> rows)
        {
            int Find(int old)
            {
                if (old < 0 || old >= Rows.Count)
                {
                    return -1;
                }

                for (var i = 0; i < rows.Count; i++)
                {
                    if (rows[i].IsSameRow(Rows[old]))
                    {
                        return i;
                    }
                }

                return -1;
            }

            _selected = Find(_selected);
            _pressed = Find(_pressed);
            Rows = rows;

            // 行がずれると、乗せていた行は別のホストになる。乗せ直すまで色と文を消す
            _hover = -1;
            _pane._tip.SetToolTip(this, null);
        }

        /// <summary>グループの行の高さ。ホストの行は名前とユーザー名の 2 行。</summary>
        private int GroupRowHeight => _pane.S(24);

        private int HostRowHeight => _pane.S(36);

        // 行の上端 (最後に全体の下端)、省略したホスト名とユーザー名。Relayout で作る
        private int[] _tops = [0];
        private string?[] _titles = [];
        private string?[] _users = [];

        private int Indent => _pane.S(18);

        private int Top0 => _pane.S(6);

        /// <summary>深さ d の行の、中身 (帯や四角) の左端。</summary>
        private int ContentX(int depth) => _pane.S(8) + (depth * Indent);

        /// <summary>深さ c の行の子をつなぐ縦線の x。</summary>
        private float GuideX(int column) => _pane.S(8) + (column * Indent) + (_pane.S(18) / 2f) - 0.5f;

        /// <summary>すべてのホストの行。1 台につき 1 行 (お気に入りも、元のグループの行だけ)。</summary>
        public IEnumerable<HostTreeRow> AllHostRows() =>
            _pane._windows.Tree?.Build(new HashSet<Guid>()).Where(r => r.Kind == HostTreeRowKind.Host && !r.InFavorites) ?? [];

        public void Relayout()
        {
            var width = Math.Max(_pane.S(60), Parent?.ClientSize.Width ?? Width);
            var tops = new int[Rows.Count + 1];
            var y = Top0;
            for (var i = 0; i < Rows.Count; i++)
            {
                tops[i] = y;
                y += Rows[i].Kind == HostTreeRowKind.Host ? HostRowHeight : GroupRowHeight;
            }

            tops[Rows.Count] = y;
            _tops = tops;
            Size = new Size(width, y + _pane.S(6));
            MakeLabels();
            if (_selected >= Rows.Count)
            {
                _selected = -1;
            }
        }

        /// <summary>
        /// 欄の幅に入らないホスト名とユーザー名は、真ん中を「…」にして前と後ろを残す。
        /// ちがうホスト名どうしと、同じ接続先のちがうユーザー名どうしは、省略しても同じ見た目にならないようにする。
        /// 今のタブのホスト名は太字になるので、どの行も太字で測る (タブを切り替えても省略が変わらない)。
        /// </summary>
        private void MakeLabels()
        {
            var titles = new string?[Rows.Count];
            var users = new string?[Rows.Count];
            var hostRows = Enumerable.Range(0, Rows.Count).Where(i => Rows[i].Host is not null).ToArray();
            const TextFormatFlags measure = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            bool Fits(string text, Font font, int width) =>
                TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), measure).Width <= width;

            var fitted = MiddleEllipsis.FitDistinct(
                hostRows.Select(i => Rows[i].Host!.Title).ToArray(),
                (k, s) => Fits(s, Bold, TitleWidth(hostRows[k])));
            for (var k = 0; k < hostRows.Length; k++)
            {
                titles[hostRows[k]] = fitted[k];
            }

            foreach (var twins in hostRows.GroupBy(i => HostTree.TargetKeyOf(Rows[i].Host!)))
            {
                var members = twins.ToArray();
                var names = MiddleEllipsis.FitDistinct(
                    members.Select(i => Rows[i].Host!.UserName.Trim()).ToArray(),
                    (k, s) => Fits(s, Small, UserWidth(members[k])));
                for (var k = 0; k < members.Length; k++)
                {
                    users[members[k]] = names[k];
                }
            }

            _titles = titles;
            _users = users;
        }

        private int Right => Width - _pane.S(6); // グループの帯と欄の右端の間は 6 px

        private int TextLeft(int i) => ContentX(Rows[i].Depth) + _pane.S(18);

        /// <summary>ホスト名の欄。右に接続中の点と、お気に入りの星の場所を空ける。</summary>
        private int TitleWidth(int i)
        {
            var row = Rows[i];
            var starred = row.Host!.Favorite && !row.InFavorites;
            return Math.Max(0, Right - (_pane.S(18) + (starred ? _pane.S(14) : 0)) - TextLeft(i));
        }

        /// <summary>ユーザー名の欄 (2 行目)。点と星は 1 行目にあるので、右端の近くまで使う。</summary>
        private int UserWidth(int i) => Math.Max(0, Right - _pane.S(4) - TextLeft(i));

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            _bold?.Dispose();
            _small?.Dispose();
            _bold = null;
            _small = null;
            if (_pane is not null)
            {
                Relayout();
            }
        }

        private Font Bold => _bold ??= new Font(Font, FontStyle.Bold);

        private Font Small => _small ??= new Font(Font.FontFamily, Font.SizeInPoints * 0.85f);

        private int RowAt(Point p)
        {
            if (Rows.Count == 0 || _tops.Length != Rows.Count + 1 || p.Y < _tops[0] || p.Y >= _tops[^1])
            {
                return -1;
            }

            var i = Array.BinarySearch(_tops, 0, Rows.Count, p.Y);
            return i >= 0 ? i : ~i - 1;
        }

        private Rectangle RowRect(int i) => _tops.Length == Rows.Count + 1
            ? new(0, _tops[i], Width, _tops[i + 1] - _tops[i])
            : Rectangle.Empty;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Back);
            if (Rows.Count == 0)
            {
                TextRenderer.DrawText(g, "ホストがありません", Font, new Rectangle(_pane.S(10), Top0, Width - _pane.S(20), GroupRowHeight), Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            var tree = _pane._windows.Tree;
            var connected = _pane.ConnectedHosts();
            var current = _pane._current();
            var right = Right;
            if (_titles.Length != Rows.Count || _tops.Length != Rows.Count + 1)
            {
                Relayout();
            }
            using var linePen = new Pen(Color.FromArgb(0xA3, 0xA3, 0xA3), Math.Max(1f, _pane.S(12) / 10f));
            var radius = _pane.S(5);

            for (var i = 0; i < Rows.Count; i++)
            {
                var row = Rows[i];
                var r = RowRect(i);
                if (!e.ClipRectangle.IntersectsWith(r))
                {
                    continue;
                }

                // ホストの行は 2 行。線・四角・点・星は 1 行目 (名前) の高さにそろえる
                var mid = row.Kind == HostTreeRowKind.Host ? r.Top + _pane.S(12) : r.Top + (r.Height / 2f);
                DrawGuides(g, linePen, row, r, mid, radius);

                var cx = ContentX(row.Depth);
                if (row.Kind == HostTreeRowKind.Group)
                {
                    DrawGroup(g, linePen, row, r, cx, right, mid, i == _hover);
                    continue;
                }

                var host = row.Host!;
                var isCurrent = host.Id == current;
                var box = new Rectangle(cx - _pane.S(3), r.Top + _pane.S(2), right - (cx - _pane.S(3)), r.Height - _pane.S(4));
                if (isCurrent)
                {
                    HostListBox.FillRound(g, box, _pane.S(3), Color.FromArgb(0xDC, 0xE8, 0xF8), Color.FromArgb(0x25, 0x63, 0xA8), dashed: false);
                }
                else if (i == _selected && Focused)
                {
                    HostListBox.FillRound(g, box, _pane.S(3), Color.FromArgb(0xEE, 0xF3, 0xFA), Color.FromArgb(0x9D, 0xB9, 0xDF), dashed: false);
                }
                else if (i == _hover)
                {
                    HostListBox.FillRound(g, box, _pane.S(3), Color.FromArgb(0xF0, 0xF0, 0xEE), Color.FromArgb(0xF0, 0xF0, 0xEE), dashed: false);
                }

                // ホストの色の四角 (色がなければ灰色の枠だけ)
                var size = _pane.S(10);
                var square = new Rectangle(cx + _pane.S(2), (int)Math.Round(mid - (size / 2f)), size, size);
                if (Ui.ToColor(tree?.LineColorOf(host)) is { } hc)
                {
                    HostListBox.FillRound(g, square, _pane.S(2), hc, hc, dashed: false);
                }
                else
                {
                    HostListBox.FillRound(g, square, _pane.S(2), Color.White, Color.FromArgb(0xBD, 0xBD, 0xBD), dashed: false);
                }

                // お気に入りの星 (「お気に入り」の中では、見出しにあるので付けない)
                var starred = host.Favorite && !row.InFavorites;
                if (starred)
                {
                    var star = _pane.S(11);
                    StarIcon.Draw(g, new RectangleF(right - _pane.S(28), mid - (star / 2f), star, star), filled: true);
                }

                // 1 行目にホスト名、2 行目にユーザー名 (薄めの灰色)。入らなければ真ん中を「…」にしてある
                var textLeft = TextLeft(i);
                var titleRect = new Rectangle(textLeft, r.Top + _pane.S(3), TitleWidth(i), _pane.S(18));
                var font = isCurrent ? Bold : Font;
                const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                TextRenderer.DrawText(g, _titles[i] ?? host.Title, font, titleRect, Color.FromArgb(0x20, 0x21, 0x24), flags);
                if (_users[i] is { Length: > 0 } user)
                {
                    var userRect = new Rectangle(textLeft, r.Top + _pane.S(19), UserWidth(i), _pane.S(14));
                    TextRenderer.DrawText(g, user, Small, userRect, Muted, flags);
                }

                if (connected.Contains(host.Id))
                {
                    var d = _pane.S(8);
                    var mode = g.SmoothingMode;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using var brush = new SolidBrush(Color.FromArgb(0x2E, 0x8B, 0x57));
                    g.FillEllipse(brush, right - _pane.S(12), mid - (d / 2f), d, d);
                    g.SmoothingMode = mode;
                }
            }
        }

        /// <summary>左の列の線。│ は通るだけ、├ は枝分かれ、└ は角を丸くして終わる。</summary>
        private void DrawGuides(Graphics g, Pen pen, HostTreeRow row, Rectangle r, float mid, int radius)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (var c = 0; c < row.Guides.Count; c++)
            {
                var x = GuideX(c);
                var end = ContentX(c + 1) - _pane.S(1);
                switch (row.Guides[c])
                {
                    case HostTreeGuide.Pass:
                        g.DrawLine(pen, x, r.Top, x, r.Bottom);
                        break;
                    case HostTreeGuide.Tee:
                        g.DrawLine(pen, x, r.Top, x, r.Bottom);
                        g.DrawLine(pen, x, mid, end, mid);
                        break;
                    case HostTreeGuide.Elbow:
                        using (var path = new GraphicsPath())
                        {
                            var k = Math.Min(radius, (int)(mid - r.Top));
                            path.AddLine(x, r.Top, x, mid - k);
                            path.AddArc(x, mid - (k * 2), k * 2, k * 2, 180, -90);
                            path.AddLine(x + k, mid, end, mid);
                            g.DrawPath(pen, path);
                        }

                        break;
                }
            }

            g.SmoothingMode = mode;
        }

        /// <summary>グループの見出し: 名前から欄の右端近くまでの、グループの色の帯。子のグループは薄く。</summary>
        private void DrawGroup(Graphics g, Pen linePen, HostTreeRow row, Rectangle r, int cx, int right, float mid, bool hover)
        {
            var tree = _pane._windows.Tree;
            var color = row.Group is { } group ? Ui.ToColor(tree?.ColorOfGroup(group)) : null;
            var fill = row.IsFavorites ? Color.FromArgb(0xFB, 0xEB, 0xC0) : color ?? Color.FromArgb(0xEC, 0xEC, 0xEA);
            if (row.Depth > 0 && color is { } c)
            {
                fill = Blend(c, Color.White, 0.45);
            }

            if (hover)
            {
                fill = Blend(fill, Color.Black, 0.05);
            }

            var band = new Rectangle(cx, r.Top + _pane.S(2), right - cx, r.Height - _pane.S(4));
            HostListBox.FillRound(g, band, _pane.S(5), fill, Blend(fill, Color.Black, 0.15), dashed: false);

            // 開いていて中身があれば、帯の下から子の線を下ろす
            if (row.HasChildren && !row.Collapsed)
            {
                var x = GuideX(row.Depth);
                g.DrawLine(linePen, x, band.Bottom, x, r.Bottom);
            }

            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            var arrow = new Rectangle(cx + _pane.S(2), r.Top, _pane.S(14), r.Height);
            TextRenderer.DrawText(g, row.Collapsed ? "▸" : "▾", Font, arrow, Color.FromArgb(0x44, 0x44, 0x44), flags | TextFormatFlags.HorizontalCenter);
            var name = row.IsFavorites ? "お気に入り" : row.Group?.Name ?? "グループなし";
            if (row.IsFavorites)
            {
                var star = _pane.S(12);
                StarIcon.Draw(g, new RectangleF(right - _pane.S(18), mid - (star / 2f), star, star), filled: true);
            }

            var text = new Rectangle(cx + _pane.S(19), r.Top, Math.Max(0, right - cx - _pane.S(row.IsFavorites ? 40 : 25)), r.Height);
            TextRenderer.DrawText(g, name, Bold, text, Color.FromArgb(0x20, 0x21, 0x24), flags);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var i = RowAt(e.Location);
            if (i != _hover)
            {
                InvalidateRow(_hover);
                _hover = i;
                InvalidateRow(_hover);
                var tip = i >= 0 && Rows[i].Host is { } h ? HostTree.TipOf(h) : null;
                _pane._tip.SetToolTip(this, tip);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            InvalidateRow(_hover);
            _hover = -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var i = RowAt(e.Location);
            if (i < 0)
            {
                return;
            }

            if (e.Clicks == 1)
            {
                _pressed = i;
            }

            Select(i);
            var row = Rows[i];
            if (e.Button == MouseButtons.Left && row.Kind == HostTreeRowKind.Group && e.Clicks == 1)
            {
                _pane.ToggleGroup(row);
            }
            else if (e.Button == MouseButtons.Right && row.Host is { } host)
            {
                _pane.ShowHostMenu(host, PointToScreen(e.Location));
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            var i = RowAt(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && i == _pressed && Rows[i].Host is { } host)
            {
                _pane.Connect(host);
            }
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Up or Keys.Down or Keys.Enter or Keys.Left or Keys.Right || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Rows.Count == 0)
            {
                return;
            }

            switch (e.KeyCode)
            {
                case Keys.Up:
                    Select(Math.Max(0, _selected - 1));
                    e.Handled = true;
                    break;
                case Keys.Down:
                    Select(Math.Min(Rows.Count - 1, _selected + 1));
                    e.Handled = true;
                    break;
                case Keys.Enter when _selected >= 0:
                    if (Rows[_selected].Host is { } host)
                    {
                        _pane.Connect(host);
                    }
                    else
                    {
                        _pane.ToggleGroup(Rows[_selected]);
                    }

                    e.Handled = true;
                    break;
                case Keys.Left or Keys.Right when _selected >= 0 && Rows[_selected].Kind == HostTreeRowKind.Group:
                    if (Rows[_selected].Collapsed == (e.KeyCode == Keys.Right))
                    {
                        _pane.ToggleGroup(Rows[_selected]);
                    }

                    e.Handled = true;
                    break;
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            InvalidateRow(_selected);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            InvalidateRow(_selected);
        }

        private void Select(int i)
        {
            InvalidateRow(_selected);
            _selected = i;
            InvalidateRow(_selected);
            if (!Focused)
            {
                Focus();
            }

            if (i >= 0 && Parent is ScrollableControl scroll)
            {
                // 見えるところまで送る
                var r = RowRect(i);
                var view = scroll.ClientRectangle;
                var top = -scroll.AutoScrollPosition.Y;
                if (r.Top < top)
                {
                    scroll.AutoScrollPosition = new Point(0, r.Top);
                }
                else if (r.Bottom > top + view.Height)
                {
                    scroll.AutoScrollPosition = new Point(0, r.Bottom - view.Height);
                }
            }
        }

        private void InvalidateRow(int i)
        {
            if (i >= 0 && i < Rows.Count)
            {
                Invalidate(RowRect(i));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _bold?.Dispose();
                _small?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
