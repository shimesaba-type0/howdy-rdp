using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HowdyRdp.App.Forms;

/// <summary>バーに並べるタブ 1 つ。色は "#RRGGBB" か null。</summary>
internal sealed record OverlayTab(string Title, string? Color, bool Selected);

/// <summary>つまみとバーに出す中身。セッションのウィンドウが今の状態から作る。</summary>
internal sealed record OverlayModel(
    string HostTitle,
    string? HostColor,
    string? GroupName,
    string? GroupColor,
    IReadOnlyList<OverlayTab> Tabs,
    bool CanDetach,
    bool CanMoveBack)
{
    public static readonly OverlayModel Empty = new("", null, null, null, [], false, false);
}

/// <summary>
/// セッションのウィンドウの上部に出す「つまみ」と、つまみの ▾ で降りてくる「バー」。
/// どちらもリモートの画面 (RDP の部品) の上に重ねるので、出し入れしてもリモートの解像度は変わらない。
/// RDP の部品の上には普通の部品を重ねられないので、セッションのウィンドウに付いて動く、枠なしの小さな別ウィンドウにしている。
/// <list type="bullet">
/// <item>つまみ: ⋮⋮ (左右に動かす)・ホスト名・キー ▾・固定・▾。3 秒さわらないと細い線にたたみ、線にマウスを乗せると戻る。</item>
/// <item>バー: ▾ を押したときだけ開く。グループ名・タブ・別のウィンドウで開く。マウスが離れると 1.5 秒で閉じる (固定中は閉じない)。</item>
/// </list>
/// つまみの位置はウィンドウごとに覚えておき、ウィンドウの内側からはみ出さないようにする (大きさを変えたときも内側に戻す)。
/// </summary>
internal sealed class SessionOverlay : IDisposable
{
    private const int HideBarAfterMs = 1500;
    private const int FoldAfterMs = 3000;
    private const string GripId = "grip";
    private const string KeysId = "keys";
    private const string PinId = "pin";
    private const string OpenId = "open";
    private const string DetachId = "detach";
    private const string BackId = "back";

    /// <summary>ホストに色がないときの、つまみと線の色。</summary>
    internal const string NoColor = "#C8C8C8";

    private readonly Form _owner;
    private readonly Func<Rectangle> _area;
    private readonly OverlayForm _handle = new();
    private readonly OverlayForm _bar = new() { Shadow = true };
    private readonly ChipBar _handleChips = new();
    private readonly ChipBar _barChips = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private OverlayModel _model = OverlayModel.Empty;
    private Font? _font;
    private Font? _bold;
    private Font? _small;

    /// <summary>つまみの中心の位置 (リモートの画面の幅に対する割合)。ウィンドウごとに覚える。</summary>
    private double _position = 0.5;
    private bool _barShown;
    private bool _pinned;
    private bool _folded;
    private long _lastInside = Environment.TickCount64;
    private int? _dragStartX;
    private double _dragStartPosition;
    private bool _disposed;

    /// <param name="owner">セッションのウィンドウ。</param>
    /// <param name="area">つまみとバーを重ねる範囲 (リモートの画面、画面の座標)。</param>
    public SessionOverlay(Form owner, Func<Rectangle> area)
    {
        _owner = owner;
        _area = area;
        _handle.Controls.Add(_handleChips);
        _bar.Controls.Add(_barChips);
        _handleChips.Dock = DockStyle.Fill;
        _barChips.Dock = DockStyle.Fill;
        _barChips.Stretch = true;

        _handleChips.ChipMouseDown += OnHandleMouseDown;
        _handleChips.MouseMove += (_, _) => DragTo(Cursor.Position.X);
        _handleChips.MouseUp += (_, _) => EndDrag();
        _handleChips.MouseCaptureChanged += (_, _) => EndDrag();
        _handleChips.ChipClick += OnHandleClick;
        _barChips.ChipClick += OnBarClick;

        _owner.Move += (_, _) => Place();
        _owner.Resize += (_, _) => Place();
        _owner.VisibleChanged += (_, _) => Place();
        _owner.DpiChanged += (_, _) => Relayout();
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
    }

    /// <summary>キーを送るメニュー (つまみの「キー ▾」で出す)。中身はセッションのウィンドウが入れる。</summary>
    public ContextMenuStrip KeysMenu { get; } = new();

    /// <summary>ほかのメニュー (タブの右クリックなど) が開いているか。開いている間はバーを閉じない。</summary>
    public Func<bool>? OtherMenuOpen { get; set; }

    public event Action<int>? TabSelected;

    public event Action<int>? TabCloseRequested;

    /// <summary>タブを右クリックした (タブの番号と、画面の座標)。</summary>
    public event Action<int, Point>? TabMenuRequested;

    public event Action? DetachRequested;

    public event Action? MoveBackRequested;

    /// <summary>バーが出ているか (テスト用・表示の確認用)。</summary>
    public bool BarShown => _barShown;

    /// <summary>今の状態に合わせて、つまみとバーの中身を作り直す。</summary>
    public void Update(OverlayModel model)
    {
        _model = model;
        Relayout();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
        KeysMenu.Dispose();
        _handle.Dispose();
        _bar.Dispose();
        _font?.Dispose();
        _bold?.Dispose();
        _small?.Dispose();
    }

    private float Scale => _owner.DeviceDpi / 96f;

    private int Px(float value) => Math.Max(1, (int)Math.Round(value * Scale));

    private void Relayout()
    {
        if (_disposed)
        {
            return;
        }

        var family = SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif;
        var size = 12f * Scale;
        if (_font is null || Math.Abs(_font.Size - size) > 0.01f)
        {
            _font?.Dispose();
            _bold?.Dispose();
            _small?.Dispose();
            _font = new Font(family, size, FontStyle.Regular, GraphicsUnit.Pixel);
            _bold = new Font(family, size, FontStyle.Bold, GraphicsUnit.Pixel);
            _small = new Font(family, 11f * Scale, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        BuildHandle();
        BuildBar();
        Place();
    }

    private void BuildHandle()
    {
        var hostHex = Ui.ToColor(_model.HostColor) is null ? NoColor : _model.HostColor!;
        var host = Ui.ToColor(hostHex)!.Value;
        var text = Ui.TextOn(hostHex);
        var button = Blend(host, Color.White, 0.6);
        var dark = Color.FromArgb(0x1F, 0x1F, 0x1F);

        _handleChips.Fill = host;
        _handleChips.BottomBorder = 0;
        _handleChips.Padding = new Padding(Px(6), 0, Px(6), 0);
        _handleChips.Gap = Px(4);
        _handleChips.Chips.Clear();
        if (!_folded)
        {
            _handleChips.Chips.Add(new Chip
            {
                Id = GripId,
                Text = "⋮⋮",
                Font = _bold!,
                Fore = text,
                PadLeft = Px(6),
                PadRight = Px(2),
                Cursor = Cursors.SizeWE,
            });
            _handleChips.Chips.Add(new Chip
            {
                Text = _model.HostTitle,
                Font = _bold!,
                Fore = text,
                PadLeft = Px(2),
                PadRight = Px(8),
                MaxWidth = Px(220),
            });
            _handleChips.Chips.Add(Button(KeysId, "キー ▾", button, dark, Color.Empty));
            _handleChips.Chips.Add(_pinned
                ? Button(PinId, "固定中", dark, Color.White, Color.FromArgb(0x88, 0x88, 0x88))
                : Button(PinId, "固定", Color.White, dark, Color.FromArgb(0x88, 0x88, 0x88)));
            _handleChips.Chips.Add(Button(OpenId, _barShown ? "▴" : "▾", button, dark, Color.Empty));
        }

        _handle.BottomRadius = _folded ? Px(5) : Px(8);
        _handleChips.Invalidate();
    }

    private Chip Button(string id, string text, Color back, Color fore, Color border) => new()
    {
        Id = id,
        Text = text,
        Font = _font!,
        Back = back,
        Fore = fore,
        Border = border,
        Height = Px(22),
        PadLeft = Px(8),
        PadRight = Px(8),
        Radius = Px(4),
        Cursor = Cursors.Hand,
    };

    private void BuildBar()
    {
        var hostHex = Ui.ToColor(_model.HostColor) is null ? NoColor : _model.HostColor!;
        var dark = Color.FromArgb(0x1F, 0x1F, 0x1F);
        _barChips.Fill = Color.White;
        _barChips.BottomBorder = Px(3);
        _barChips.BottomBorderColor = Ui.ToColor(hostHex)!.Value;
        _barChips.Padding = new Padding(Px(8), 0, Px(8), 0);
        _barChips.Gap = Px(6);
        _barChips.Chips.Clear();

        if (!string.IsNullOrEmpty(_model.GroupName))
        {
            var group = Ui.ToColor(_model.GroupColor);
            _barChips.Chips.Add(new Chip
            {
                Text = _model.GroupName,
                Font = _small!,
                Back = group ?? Color.FromArgb(0xE6, 0xE6, 0xE6),
                Fore = group is null ? dark : Ui.TextOn(_model.GroupColor),
                Height = Px(20),
                PadLeft = Px(8),
                PadRight = Px(8),
                Radius = Px(4),
                MaxWidth = Px(160),
            });
        }

        for (var i = 0; i < _model.Tabs.Count; i++)
        {
            var tab = _model.Tabs[i];
            var hex = Ui.ToColor(tab.Color) is null ? NoColor : tab.Color!;
            var color = Ui.ToColor(hex)!.Value;
            _barChips.Chips.Add(new Chip
            {
                Id = "tab",
                Index = i,
                Text = tab.Title,
                Font = tab.Selected ? _bold! : _font!,
                Back = tab.Selected ? color : Color.White,
                Fore = tab.Selected ? Ui.TextOn(hex) : dark,
                Border = color,
                Height = Px(22),
                PadLeft = Px(12),
                PadRight = Px(12),
                Radius = Px(11),
                MaxWidth = Px(200),
                MinWidth = Px(56),
                Cursor = Cursors.Hand,
            });
        }

        _barChips.Chips.Add(new Chip { Spacer = true });
        var border = Color.FromArgb(0xD0, 0xD0, 0xD0);
        if (_model.CanDetach)
        {
            _barChips.Chips.Add(Button(DetachId, "別のウィンドウで開く", Color.White, dark, border) with { Height = Px(24) });
        }

        if (_model.CanMoveBack)
        {
            _barChips.Chips.Add(Button(BackId, "メインのウィンドウに戻す", Color.White, dark, border) with { Height = Px(24) });
        }

        _barChips.Invalidate();
    }

    /// <summary>リモートの画面の場所が変わった (左のツリーを開け閉めした) ので、置き直す。</summary>
    public void Reposition() => Place();

    /// <summary>つまみとバーを、セッションのウィンドウの今の位置と大きさに合わせて置く。</summary>
    private void Place()
    {
        if (_disposed || _owner.IsDisposed)
        {
            return;
        }

        if (_owner.WindowState == FormWindowState.Minimized)
        {
            // 最小化の間は Windows が持ち主といっしょに隠す
            return;
        }

        var area = _owner.Visible && _owner.IsHandleCreated ? _area() : Rectangle.Empty;
        if (area.Width <= 0 || area.Height <= 0 || _model.Tabs.Count == 0)
        {
            _bar.Hide();
            _handle.Hide();
            return;
        }

        var barHeight = Px(37);
        if (_barShown)
        {
            _bar.Bounds = new Rectangle(area.Left, area.Top, area.Width, barHeight);
            ShowOwned(_bar);
        }
        else
        {
            _bar.Hide();
        }

        var top = _barShown ? area.Top + barHeight : area.Top;
        var size = _folded ? new Size(Px(120), Px(7)) : new Size(_handleChips.PreferredWidth, Px(32));
        var margin = Px(4);
        var center = area.Left + (int)Math.Round(_position * area.Width);
        var left = center - (size.Width / 2);
        if (size.Width + (margin * 2) >= area.Width)
        {
            left = area.Left;
        }
        else
        {
            left = Math.Clamp(left, area.Left + margin, area.Right - size.Width - margin);
        }

        _handle.Bounds = new Rectangle(left, top, size.Width, size.Height);
        if (!_folded)
        {
            // はみ出しを直した位置を覚え直す (左端に沈んで戻せない、を防ぐ)
            _position = (left + (size.Width / 2.0) - area.Left) / area.Width;
        }

        ShowOwned(_handle);
    }

    private void ShowOwned(OverlayForm form)
    {
        if (form.Visible)
        {
            return;
        }

        if (form.Owner is null)
        {
            form.Show(_owner);
        }
        else
        {
            form.Show();
        }
    }

    private void OnTick()
    {
        if (_disposed || !_owner.Visible || _owner.WindowState == FormWindowState.Minimized || _model.Tabs.Count == 0)
        {
            return;
        }

        var now = Environment.TickCount64;
        var inside = _dragStartX is not null || KeysMenu.Visible || OtherMenuOpen?.Invoke() == true || CursorIsOver();
        if (inside)
        {
            _lastInside = now;
            if (_folded)
            {
                _folded = false;
                Relayout();
            }

            return;
        }

        var idle = now - _lastInside;
        if (_barShown && !_pinned && idle >= HideBarAfterMs)
        {
            // バーを閉じたら、そこから 3 秒でつまみをたたむ
            _barShown = false;
            _lastInside = now;
            Relayout();
            return;
        }

        if (!_folded && !_barShown && idle >= FoldAfterMs)
        {
            _folded = true;
            Relayout();
        }
    }

    /// <summary>マウスがつまみかバーの上にあるか。ほかのウィンドウが上に重なっているときは、乗っていないとみなす。</summary>
    private bool CursorIsOver()
    {
        var hwnd = WindowFromPoint(Cursor.Position);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var form = Control.FromChildHandle(hwnd)?.FindForm();
        return ReferenceEquals(form, _handle) || ReferenceEquals(form, _bar);
    }

    private void OnHandleMouseDown(Chip chip, MouseEventArgs e)
    {
        if (chip.Id == GripId && e.Button == MouseButtons.Left)
        {
            _dragStartX = Cursor.Position.X;
            _dragStartPosition = _position;
            _handleChips.Capture = true;
        }
    }

    private void DragTo(int screenX)
    {
        if (_dragStartX is not { } start)
        {
            return;
        }

        var area = _area();
        if (area.Width <= 0)
        {
            return;
        }

        _position = Math.Clamp(_dragStartPosition + ((screenX - start) / (double)area.Width), 0, 1);
        Place();
    }

    private void EndDrag()
    {
        if (_dragStartX is null)
        {
            return;
        }

        _dragStartX = null;
        _handleChips.Capture = false;
        _lastInside = Environment.TickCount64;
        Place();
    }

    private void OnHandleClick(Chip chip, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        _lastInside = Environment.TickCount64;
        switch (chip.Id)
        {
            case KeysId:
                if (KeysMenu.Visible)
                {
                    KeysMenu.Close();
                }
                else
                {
                    KeysMenu.Show(_handleChips, new Point(chip.Bounds.Left, chip.Bounds.Bottom + Px(4)));
                }

                break;
            case PinId:
                _pinned = !_pinned;
                if (_pinned)
                {
                    _barShown = true;
                }

                Relayout();
                break;
            case OpenId:
                if (_barShown || _pinned)
                {
                    _barShown = false;
                    _pinned = false;
                }
                else
                {
                    _barShown = true;
                }

                Relayout();
                break;
        }
    }

    private void OnBarClick(Chip chip, MouseEventArgs e)
    {
        _lastInside = Environment.TickCount64;

        // ウィンドウを閉じることもあるので、クリックの処理が終わってから呼ぶ
        if (chip.Id == "tab")
        {
            var index = chip.Index;
            switch (e.Button)
            {
                case MouseButtons.Left:
                    Later(() => TabSelected?.Invoke(index));
                    break;
                case MouseButtons.Middle:
                    Later(() => TabCloseRequested?.Invoke(index));
                    break;
                case MouseButtons.Right:
                    var point = Cursor.Position;
                    Later(() => TabMenuRequested?.Invoke(index, point));
                    break;
            }
        }
        else if (e.Button == MouseButtons.Left && chip.Id == DetachId)
        {
            Later(() => DetachRequested?.Invoke());
        }
        else if (e.Button == MouseButtons.Left && chip.Id == BackId)
        {
            Later(() => MoveBackRequested?.Invoke());
        }
    }

    private void Later(Action action)
    {
        if (!_owner.IsDisposed && _owner.IsHandleCreated)
        {
            _owner.BeginInvoke(action);
        }
    }

    /// <summary>a に b を amount の割合で混ぜた色 (半透明の白を重ねたのと同じ見た目を、不透明な色で出す)。</summary>
    internal static Color Blend(Color a, Color b, double amount) => Color.FromArgb(
        (int)Math.Round((a.R * (1 - amount)) + (b.R * amount)),
        (int)Math.Round((a.G * (1 - amount)) + (b.G * amount)),
        (int)Math.Round((a.B * (1 - amount)) + (b.B * amount)));

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
}

/// <summary>
/// セッションのウィンドウに付いて動く、枠なしの小さなウィンドウ。
/// 押してもアクティブにならない (リモートの画面のキーボードのフォーカスを奪わない)。タスク バーにも出ない。
/// </summary>
internal sealed class OverlayForm : Form
{
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int CsDropShadow = 0x00020000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private int _bottomRadius;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ControlBox = false;
        MinimumSize = new Size(1, 1);
        Text = "";
    }

    /// <summary>影を付けるか (作る前に決める)。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Shadow { get; init; }

    /// <summary>下の角の丸み (ピクセル)。0 なら四角。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int BottomRadius
    {
        get => _bottomRadius;
        set
        {
            if (_bottomRadius != value)
            {
                _bottomRadius = value;
                UpdateRegion();
            }
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExNoActivate | WsExToolWindow;
            if (Shadow)
            {
                cp.ClassStyle |= CsDropShadow;
            }

            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmMouseActivate)
        {
            m.Result = MaNoActivate;
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateRegion();
    }

    private void UpdateRegion()
    {
        var old = Region;
        if (_bottomRadius <= 0 || Width <= 0 || Height <= 0)
        {
            Region = null;
        }
        else
        {
            using var path = ChipBar.RoundedRect(new Rectangle(0, 0, Width, Height), 0, _bottomRadius);
            Region = new Region(path);
        }

        old?.Dispose();
    }
}

/// <summary>つまみやバーに並べる 1 つ (文字・ボタン・すき間)。</summary>
internal sealed record Chip
{
    public string Id { get; init; } = "";

    public int Index { get; init; }

    public string Text { get; init; } = "";

    public Font? Font { get; init; }

    public Color Back { get; init; } = Color.Empty;

    public Color Fore { get; init; } = Color.Black;

    public Color Border { get; init; } = Color.Empty;

    /// <summary>高さ。0 なら並びの高さいっぱい。</summary>
    public int Height { get; init; }

    public int PadLeft { get; init; }

    public int PadRight { get; init; }

    public int Radius { get; init; }

    /// <summary>幅の上限 (長い名前は「…」で切る)。0 なら上限なし。</summary>
    public int MaxWidth { get; init; }

    /// <summary>並びに入りきらないときに縮める下限。0 なら縮めない。</summary>
    public int MinWidth { get; init; }

    /// <summary>残りの幅を埋めるすき間。</summary>
    public bool Spacer { get; init; }

    public Cursor? Cursor { get; init; }

    public Rectangle Bounds { get; set; }
}

/// <summary>チップを横 1 列に並べて描く部品。クリックはチップごとに知らせる。</summary>
internal sealed class ChipBar : Control
{
    private Chip? _down;
    private MouseButtons _downButton;

    public ChipBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public List<Chip> Chips { get; } = [];

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color Fill { get; set; } = Color.White;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Gap { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int BottomBorder { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color BottomBorderColor { get; set; } = Color.Empty;

    /// <summary>幅いっぱいに広げる (すき間のチップが残りを埋める)。false なら中身に合わせた幅。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Stretch { get; set; }

    public event Action<Chip, MouseEventArgs>? ChipMouseDown;

    public event Action<Chip, MouseEventArgs>? ChipClick;

    /// <summary>中身がちょうど入る幅。</summary>
    public int PreferredWidth => Padding.Horizontal + Natural().Sum() + (Gap * Math.Max(0, Chips.Count - 1));

    internal static GraphicsPath RoundedRect(Rectangle r, int topRadius, int bottomRadius)
    {
        var path = new GraphicsPath();
        var t = Math.Min(topRadius * 2, Math.Min(r.Width, r.Height));
        var b = Math.Min(bottomRadius * 2, Math.Min(r.Width, r.Height));
        if (t > 0)
        {
            path.AddArc(r.Left, r.Top, t, t, 180, 90);
            path.AddArc(r.Right - t, r.Top, t, t, 270, 90);
        }
        else
        {
            path.AddLine(r.Left, r.Top, r.Right, r.Top);
        }

        if (b > 0)
        {
            path.AddArc(r.Right - b, r.Bottom - b, b, b, 0, 90);
            path.AddArc(r.Left, r.Bottom - b, b, b, 90, 90);
        }
        else
        {
            path.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
        }

        path.CloseFigure();
        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Layout2();
        var g = e.Graphics;
        g.Clear(Fill);
        if (BottomBorder > 0 && BottomBorderColor != Color.Empty)
        {
            using var line = new SolidBrush(BottomBorderColor);
            g.FillRectangle(line, 0, Height - BottomBorder, Width, BottomBorder);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var chip in Chips.Where(c => !c.Spacer && c.Bounds.Width > 0))
        {
            var r = chip.Bounds;
            if (chip.Back != Color.Empty || chip.Border != Color.Empty)
            {
                var box = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
                using var path = RoundedRect(box, chip.Radius, chip.Radius);
                if (chip.Back != Color.Empty)
                {
                    using var brush = new SolidBrush(chip.Back);
                    g.FillPath(brush, path);
                }

                if (chip.Border != Color.Empty)
                {
                    using var pen = new Pen(chip.Border);
                    g.DrawPath(pen, path);
                }
            }

            var text = new Rectangle(r.X + chip.PadLeft, r.Y, Math.Max(0, r.Width - chip.PadLeft - chip.PadRight), r.Height);
            TextRenderer.DrawText(
                g,
                chip.Text,
                chip.Font ?? Font,
                text,
                chip.Fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Layout2();
        Cursor = ChipAt(e.Location)?.Cursor ?? Cursors.Default;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Layout2();
        _down = ChipAt(e.Location);
        _downButton = e.Button;
        if (_down is not null)
        {
            ChipMouseDown?.Invoke(_down, e);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var down = _down;
        _down = null;
        if (down is not null && e.Button == _downButton && ReferenceEquals(ChipAt(e.Location), down))
        {
            ChipClick?.Invoke(down, e);
        }
    }

    private Chip? ChipAt(Point p) => Chips.FirstOrDefault(c => !c.Spacer && c.Bounds.Contains(p));

    private IEnumerable<int> Natural() => Chips.Select(NaturalWidth);

    private int NaturalWidth(Chip chip)
    {
        if (chip.Spacer)
        {
            return 0;
        }

        var text = TextRenderer.MeasureText(chip.Text, chip.Font ?? Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
        var width = text + chip.PadLeft + chip.PadRight + 2;
        return chip.MaxWidth > 0 ? Math.Min(width, chip.MaxWidth) : width;
    }

    /// <summary>チップの位置を決める (描く前とマウスの処理の前に毎回)。</summary>
    private void Layout2()
    {
        var widths = Chips.Select(NaturalWidth).ToArray();
        var inner = Height - BottomBorder;
        var gaps = Gap * Math.Max(0, Chips.Count - 1);
        var total = Padding.Horizontal + widths.Sum() + gaps;

        if (Stretch)
        {
            var extra = Width - total;
            if (extra < 0)
            {
                // 入りきらない: 縮めてよいチップ (タブ) を、下限まで同じ割合で縮める
                var shrinkable = Enumerable.Range(0, Chips.Count).Where(i => Chips[i].MinWidth > 0 && widths[i] > Chips[i].MinWidth).ToList();
                var room = shrinkable.Sum(i => widths[i] - Chips[i].MinWidth);
                if (room > 0)
                {
                    var cut = Math.Min(-extra, room);
                    foreach (var i in shrinkable)
                    {
                        widths[i] -= (int)Math.Ceiling(cut * (widths[i] - Chips[i].MinWidth) / (double)room);
                        widths[i] = Math.Max(widths[i], Chips[i].MinWidth);
                    }
                }
            }
            else
            {
                var spacers = Enumerable.Range(0, Chips.Count).Where(i => Chips[i].Spacer).ToList();
                foreach (var i in spacers)
                {
                    widths[i] = extra / spacers.Count;
                }
            }
        }

        var x = Padding.Left;
        for (var i = 0; i < Chips.Count; i++)
        {
            var chip = Chips[i];
            var h = chip.Height > 0 ? Math.Min(chip.Height, inner) : inner;
            chip.Bounds = new Rectangle(x, (inner - h) / 2, widths[i], h);
            x += widths[i] + Gap;
        }
    }
}
