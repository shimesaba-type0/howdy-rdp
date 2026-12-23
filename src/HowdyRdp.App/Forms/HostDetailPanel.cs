using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>詳細に出す、選んだホストの今の状態。</summary>
internal sealed record HostDetail(
    HostEntry Host,
    string GroupPath,
    string? GroupColor,
    string? LineColor,
    IReadOnlyList<(string Name, string? Color)> Tags,
    bool ShowUser,
    DateTimeOffset? ConnectedSince,
    DateTimeOffset? AppConnectedSince,
    string SourceName,
    string RdpText)
{
    /// <summary>デスクトップで接続中。</summary>
    public bool Connected => ConnectedSince is not null;

    /// <summary>デスクトップかアプリだけ接続のどちらかで接続中 (緑の帯を出す)。</summary>
    public bool AnyConnected => ConnectedSince is not null || AppConnectedSince is not null;

    /// <summary>削除の確認に出す名前。同じ接続先のホストがほかにもあれば、ユーザーも付ける。</summary>
    public string DeleteName => ShowUser ? $"{Host.Title} ({Host.UserName})" : Host.Title;
}

/// <summary>
/// ホスト一覧の右の詳細 (C 案)。上はセッションの窓と同じ見た目 (グループの色の帯 + ホストの色の線)。
/// 接続先・ポート・ユーザーを接続ボタンの上にまとめて大きく出す。削除はいちばん下で、その場で確認する。
/// </summary>
internal sealed class HostDetailPanel : UserControl
{
    private static readonly Color Neutral = Color.FromArgb(0xEC, 0xEB, 0xE7);
    private static readonly Color Border = Color.FromArgb(0xE6, 0xE6, 0xE6);

    private readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(0xFC, 0xFC, 0xFB) };
    private readonly DetailBody _body = new();
    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Color.FromArgb(0x55, 0x55, 0x55),
        Text = "左の一覧からホストを選んでください。\nダブルクリックか Enter で、すぐ接続もできます。",
    };
    private readonly Panel _footer = new() { Dock = DockStyle.Bottom, BackColor = Color.FromArgb(0xFC, 0xFC, 0xFB) };
    private readonly Button _edit = new() { Text = "編集 (F2)", AutoSize = true };
    private readonly Button _delete = new() { Text = "削除…", AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(0xA3, 0x27, 0x1F) };
    private readonly Panel _confirm = new() { BackColor = Color.FromArgb(0xFD, 0xEC, 0xEA), Visible = false };
    private readonly Label _confirmText = new() { AutoSize = false, UseMnemonic = false, ForeColor = Color.FromArgb(0x5C, 0x17, 0x12) };
    private readonly Button _cancelDelete = new() { Text = "やめる", AutoSize = true };
    private readonly Button _doDelete = new() { AutoSize = true, UseMnemonic = false, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0xB3, 0x26, 0x1E), ForeColor = Color.White };
    private Font? _bandFont;
    private HostDetail? _detail;

    public HostDetailPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(0xFC, 0xFC, 0xFB);

        _delete.FlatAppearance.BorderSize = 0;
        _doDelete.FlatAppearance.BorderSize = 0;
        _body.ConnectClicked += (_, _) => ConnectClicked?.Invoke(this, EventArgs.Empty);
        _body.AppClicked += (_, app) => AppClicked?.Invoke(this, app);
        _body.AppOnlyClicked += (_, _) => AppOnlyClicked?.Invoke(this, EventArgs.Empty);
        _edit.Click += (_, _) => EditClicked?.Invoke(this, EventArgs.Empty);
        _delete.Click += (_, _) => AskDelete();
        _cancelDelete.Click += (_, _) => HideConfirm();
        _doDelete.Click += (_, _) =>
        {
            HideConfirm();
            DeleteConfirmed?.Invoke(this, EventArgs.Empty);
        };

        _scroll.Controls.Add(_body);
        _scroll.Resize += (_, _) => FitBody();
        _confirm.Controls.Add(_confirmText);
        _confirm.Controls.Add(_cancelDelete);
        _confirm.Controls.Add(_doDelete);
        _footer.Controls.Add(_edit);
        _footer.Controls.Add(_delete);
        _footer.Controls.Add(_confirm);
        _footer.Layout += (_, _) => LayoutFooter();
        _footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Border);
            e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };

        Controls.Add(_scroll);
        Controls.Add(_empty);
        Controls.Add(_footer);
        ShowDetail(null);
    }

    /// <summary>大きな接続ボタン (接続中のときは押しても何もしない)。</summary>
    public event EventHandler? ConnectClicked;

    /// <summary>アプリだけ接続のアプリのボタンが押された。</summary>
    public event EventHandler<RemoteAppEntry>? AppClicked;

    /// <summary>「アプリを選ばずに接続」が押された (接続先で開いたままのアプリの窓が戻る)。</summary>
    public event EventHandler? AppOnlyClicked;

    public event EventHandler? EditClicked;

    /// <summary>その場の確認で「削除」を押した。</summary>
    public event EventHandler? DeleteConfirmed;

    public HostDetail? Detail => _detail;

    /// <summary>接続中の「何分」を描き直す (1 分ごとに呼ぶ)。</summary>
    public void RefreshTime()
    {
        if (_detail is { AnyConnected: true })
        {
            _body.Invalidate();
        }
    }

    /// <summary>出すホストを変える (null で「選んでください」)。同じホストのままなら、削除の確認は閉じない。</summary>
    public void ShowDetail(HostDetail? detail)
    {
        if (detail?.Host.Id != _detail?.Host.Id)
        {
            HideConfirm();
        }

        _detail = detail;
        var has = detail is not null;
        _scroll.Visible = has;
        _footer.Visible = has;
        _empty.Visible = !has;
        Padding = new Padding(1, has ? LogicalToDeviceUnits(36) : 0, 0, 0);
        _body.SetDetail(detail);
        FitBody();
        _doDelete.Text = detail is null ? "削除" : $"{detail.DeleteName} を削除";
        _confirmText.Text = detail is null ? "" : $"「{detail.DeleteName}」を削除します。内蔵に保存したパスワードも消えます。";
        LayoutFooter();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var pen = new Pen(Border))
        {
            e.Graphics.DrawLine(pen, 0, 0, 0, Height);
        }

        if (_detail is not { } d)
        {
            return;
        }

        // 上: グループの色の帯 (道すじ) と、ホストの色の線。セッションの窓と同じ
        _bandFont ??= new Font(Font, FontStyle.Bold);
        var band = new Rectangle(1, 0, Width - 1, LogicalToDeviceUnits(30));
        using (var brush = new SolidBrush(Ui.ToColor(d.GroupColor) ?? Neutral))
        {
            e.Graphics.FillRectangle(brush, band);
        }

        var text = d.GroupPath.Length > 0 ? d.GroupPath : "グループなし";
        var fore = d.GroupColor is null ? Color.FromArgb(0x20, 0x21, 0x24) : Ui.TextOn(d.GroupColor);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            _bandFont,
            Rectangle.Inflate(band, -LogicalToDeviceUnits(18), 0),
            fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        using (var brush = new SolidBrush(Ui.ToColor(d.LineColor) ?? Neutral))
        {
            e.Graphics.FillRectangle(brush, 1, band.Bottom, Width - 1, LogicalToDeviceUnits(6));
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        _bandFont?.Dispose();
        _bandFont = null;
        base.OnFontChanged(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bandFont?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void FitBody()
    {
        _body.Width = Math.Max(LogicalToDeviceUnits(200), _scroll.ClientSize.Width);
        _body.Relayout();
    }

    private void AskDelete()
    {
        if (_detail is null)
        {
            return;
        }

        _confirm.Visible = true;
        _edit.Visible = false;
        _delete.Visible = false;
        LayoutFooter();
        _cancelDelete.Focus();
    }

    private void HideConfirm()
    {
        _confirm.Visible = false;
        _edit.Visible = true;
        _delete.Visible = true;
        LayoutFooter();
    }

    private void LayoutFooter()
    {
        int S(int v) => LogicalToDeviceUnits(v);
        var width = _footer.ClientSize.Width;
        if (!_confirm.Visible)
        {
            _footer.Height = S(10) + Math.Max(_edit.Height, _delete.Height) + S(10);
            _edit.Location = new Point(S(18), S(10));
            _delete.Location = new Point(width - S(18) - _delete.Width, S(10) + ((_edit.Height - _delete.Height) / 2));
            return;
        }

        var inner = Math.Max(S(100), width - S(36) - S(20));
        var textHeight = TextRenderer.MeasureText(_confirmText.Text, Font, new Size(inner, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
        _confirmText.SetBounds(S(10), S(10), inner, textHeight);
        var buttonsTop = _confirmText.Bottom + S(8);
        _doDelete.Location = new Point(S(10) + inner - _doDelete.Width, buttonsTop);
        _cancelDelete.Location = new Point(_doDelete.Left - S(8) - _cancelDelete.Width, buttonsTop);
        var confirmHeight = buttonsTop + Math.Max(_doDelete.Height, _cancelDelete.Height) + S(10);
        _confirm.SetBounds(S(18), S(10), width - S(36), confirmHeight);
        _footer.Height = S(10) + confirmHeight + S(10);
    }

    /// <summary>詳細の中身 (スクロールする部分)。自分で描き、接続ボタンだけ部品を置く。</summary>
    private sealed class DetailBody : Control
    {
        private static readonly Color Dark = Color.FromArgb(0x1F, 0x1F, 0x1F);
        private static readonly Color Muted = Color.FromArgb(0x55, 0x55, 0x55);
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
        private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

        /// <summary>接続ボタンの下の行 (保管先・接続の設定・最終接続・ホスト ID) の数。</summary>
        private const int InfoRows = 4;

        private readonly ConnectButton _connect = new();
        private readonly List<Button> _appButtons = [];
        private readonly List<(Rectangle Rect, (string Name, string? Color) Tag)> _tags = [];
        private HostDetail? _detail;
        private Font? _name;
        private Font? _mono;
        private Font? _monoSmall;
        private Font? _tag;
        private Font? _small;

        // Relayout で決める位置
        private Rectangle _nameRect;
        private Rectangle _connectedRect;
        private Rectangle _targetRect;
        private int _hostHeight;
        private int _userHeight;
        private int _infoTop;
        private Rectangle _memoRect;
        private Rectangle _appsCaptionRect;

        public DetailBody()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(0xFC, 0xFC, 0xFB);
            _connect.Click += (_, _) =>
            {
                if (_detail is { Connected: false })
                {
                    ConnectClicked?.Invoke(this, EventArgs.Empty);
                }
            };
            Controls.Add(_connect);
        }

        public event EventHandler? ConnectClicked;

        public event EventHandler<RemoteAppEntry>? AppClicked;

        public event EventHandler? AppOnlyClicked;

        public void SetDetail(HostDetail? detail)
        {
            _detail = detail;
            RebuildAppButtons(detail?.Host.Apps ?? []);
            if (detail is not null)
            {
                var h = detail.Host;
                _connect.Connected = detail.Connected;
                _connect.Title = detail.Connected ? $"{h.Title} は接続中" : $"{h.Title} に接続";
                var target = h.Port == 3389 ? h.HostName : $"{h.HostName}:{h.Port}";
                _connect.Sub = h.UserName.Length > 0 ? $"{h.UserName} → {target}" : target;
                _connect.Invalidate();
            }

            Relayout();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            DisposeFonts();
            base.OnFontChanged(e);
            Relayout();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeFonts();
            }

            base.Dispose(disposing);
        }

        private int S(int v) => LogicalToDeviceUnits(v);

        /// <summary>幅に合わせて並べ直し、高さを決める。</summary>
        public void Relayout()
        {
            EnsureFonts();
            if (_detail is not { } d)
            {
                Height = 0;
                return;
            }

            var h = d.Host;
            var left = S(18);
            var width = Math.Max(S(100), Width - S(36));
            var y = S(16);

            var nameHeight = TextRenderer.MeasureText(h.Title, _name!, new Size(width, int.MaxValue), Wrap).Height;
            _nameRect = new Rectangle(left, y, width, nameHeight);
            y += nameHeight + S(8);

            // タグ (全部。幅に入らなければ折り返す)
            _tags.Clear();
            if (d.Tags.Count > 0)
            {
                var chipHeight = S(22);
                var x = left;
                foreach (var tag in d.Tags)
                {
                    var w = Math.Min(width, TextRenderer.MeasureText(tag.Name, _tag!, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + S(22));
                    if (x > left && x + w > left + width)
                    {
                        x = left;
                        y += chipHeight + S(5);
                    }

                    _tags.Add((new Rectangle(x, y, w, chipHeight), tag));
                    x += w + S(5);
                }

                y += chipHeight + S(14);
            }
            else
            {
                y += S(6);
            }

            // 接続中の帯
            if (d.AnyConnected)
            {
                _connectedRect = new Rectangle(left, y, width, S(34));
                y += _connectedRect.Height + S(14);
            }
            else
            {
                _connectedRect = Rectangle.Empty;
            }

            // 接続先・ポート・ユーザー
            var valueWidth = Math.Max(S(40), width - S(5) - S(24) - S(56) - S(10));
            _hostHeight = TextRenderer.MeasureText(h.HostName, _mono!, new Size(valueWidth, int.MaxValue), Wrap).Height;
            _userHeight = TextRenderer.MeasureText(UserText(h), _mono!, new Size(valueWidth, int.MaxValue), Wrap).Height;
            var boxHeight = S(10) + _hostHeight + S(6) + S(22) + S(6) + _userHeight + S(10);
            _targetRect = new Rectangle(left, y, width, boxHeight);
            y += boxHeight + S(14);

            _connect.SetBounds(left, y, width, S(50));
            y += S(50) + S(14);

            // アプリだけ接続のアプリ (登録したものだけ。なければ何も出さない)
            if (_appButtons.Count > 0)
            {
                _appsCaptionRect = new Rectangle(left, y, width, S(18));
                y += S(18) + S(4);
                var x = left;
                var rowHeight = 0;
                foreach (var button in _appButtons)
                {
                    var size = button.GetPreferredSize(Size.Empty);
                    var w = Math.Min(width, Math.Max(S(64), size.Width));
                    if (x > left && x + w > left + width)
                    {
                        x = left;
                        y += rowHeight + S(6);
                        rowHeight = 0;
                    }

                    button.SetBounds(x, y, w, size.Height);
                    x += w + S(6);
                    rowHeight = Math.Max(rowHeight, size.Height);
                }

                y += rowHeight + S(16);
            }
            else
            {
                _appsCaptionRect = Rectangle.Empty;
            }

            // 保管先・接続の設定・最終接続・ホスト ID
            _infoTop = y;
            y += (S(18) * InfoRows) + (S(7) * (InfoRows - 1)) + S(14);

            // メモ (全文)
            y += S(18) + S(4);
            var memo = MemoText(h);
            var memoHeight = Math.Max(S(20), TextRenderer.MeasureText(memo, Font, new Size(width - S(20), int.MaxValue), Wrap).Height);
            _memoRect = new Rectangle(left, y, width, memoHeight + S(16));
            y += _memoRect.Height + S(16);

            Height = y;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_detail is not { } d)
            {
                return;
            }

            EnsureFonts();
            var g = e.Graphics;
            var h = d.Host;

            TextRenderer.DrawText(g, h.Title, _name!, _nameRect, Dark, Wrap);

            foreach (var (rect, tag) in _tags)
            {
                HostListBox.DrawTag(g, rect, tag, _tag!, Line);
            }

            if ((d.ConnectedSince ?? d.AppConnectedSince) is { } since && !_connectedRect.IsEmpty)
            {
                HostListBox.FillRound(g, _connectedRect, S(6), Color.FromArgb(0xDD, 0xF3, 0xE4), Color.FromArgb(0xDD, 0xF3, 0xE4), dashed: false);
                var dot = new Rectangle(_connectedRect.Left + S(10), _connectedRect.Top + ((_connectedRect.Height - S(8)) / 2), S(8), S(8));
                using (var brush = new SolidBrush(Color.FromArgb(0x2E, 0x8B, 0x57)))
                {
                    var mode = g.SmoothingMode;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(brush, dot);
                    g.SmoothingMode = mode;
                }

                var fore = Color.FromArgb(0x1B, 0x4D, 0x2C);
                var inner = new Rectangle(dot.Right + S(8), _connectedRect.Top, _connectedRect.Right - S(10) - dot.Right - S(8), _connectedRect.Height);
                var state = d.Connected ? (d.AppConnectedSince is not null ? "接続中です (アプリだけ接続も)。" : "接続中です。") : "アプリだけで接続中です。";
                TextRenderer.DrawText(g, state, Font, inner, fore, Line);
                TextRenderer.DrawText(g, SinceText(since), Font, inner, fore, Line | TextFormatFlags.Right);
            }

            DrawTarget(g, d);

            if (!_appsCaptionRect.IsEmpty)
            {
                TextRenderer.DrawText(g, "アプリだけ接続 (アプリが手元のデスクトップに別の窓で出ます)", Font, _appsCaptionRect, Muted, Line);
            }

            // 保管先・接続の設定・最終接続・ホスト ID (行の数は InfoRows と合わせる)
            var labelWidth = S(84);
            var rows = new[]
            {
                ("保管先", d.SourceName, Font),
                ("接続の設定", d.RdpText, Font),
                ("最終接続", h.LastConnected?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? "まだ接続していません", Font),
                ("ホスト ID", HostEntry.ShortIdOf(h.Id), _monoSmall!),
            };
            var y = _infoTop;
            foreach (var (label, value, font) in rows)
            {
                TextRenderer.DrawText(g, label, Font, new Rectangle(_nameRect.Left, y, labelWidth, S(18)), Muted, Line);
                TextRenderer.DrawText(g, value, font, new Rectangle(_nameRect.Left + labelWidth + S(10), y, _nameRect.Width - labelWidth - S(10), S(18)), Dark, Line);
                y += S(18) + S(7);
            }

            TextRenderer.DrawText(g, "メモ", Font, new Rectangle(_memoRect.Left, _memoRect.Top - S(22), _memoRect.Width, S(18)), Muted, Line);
            HostListBox.FillRound(g, _memoRect, S(6), Color.White, Color.FromArgb(0xE3, 0xE3, 0xE3), dashed: false);
            TextRenderer.DrawText(g, MemoText(h), Font, Rectangle.Inflate(_memoRect, -S(10), -S(8)), h.Notes.Length > 0 ? Dark : Muted, Wrap);
        }

        private void DrawTarget(Graphics g, HostDetail d)
        {
            var h = d.Host;
            var box = _targetRect;
            HostListBox.FillRound(g, box, S(6), Color.White, Color.FromArgb(0xD9, 0xD9, 0xD9), dashed: false);
            using (var brush = new SolidBrush(Ui.ToColor(d.LineColor) ?? Color.FromArgb(0xBD, 0xBD, 0xBD)))
            {
                g.FillRectangle(brush, box.Left, box.Top + 1, S(5), box.Height - 2);
            }

            var labelX = box.Left + S(5) + S(12);
            var valueX = labelX + S(56) + S(10);
            var valueWidth = box.Right - S(12) - valueX;
            var y = box.Top + S(10);

            TextRenderer.DrawText(g, "接続先", Font, new Rectangle(labelX, y, S(56), S(22)), Muted, Line);
            TextRenderer.DrawText(g, h.HostName, _mono!, new Rectangle(valueX, y, valueWidth, _hostHeight), Dark, Wrap);
            y += _hostHeight + S(6);

            TextRenderer.DrawText(g, "ポート", Font, new Rectangle(labelX, y, S(56), S(22)), Muted, Line);
            var port = h.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (h.Port == 3389)
            {
                var w = HostListBox.TextWidth(g, port, _monoSmall!);
                TextRenderer.DrawText(g, port, _monoSmall!, new Rectangle(valueX, y, w, S(22)), Muted, Line);
                TextRenderer.DrawText(g, "標準", _small!, new Rectangle(valueX + w + S(6), y, valueWidth - w - S(6), S(22)), Muted, Line);
            }
            else
            {
                var w = HostListBox.TextWidth(g, port, _mono!) + S(12);
                var pill = new Rectangle(valueX, y + S(1), w, S(20));
                HostListBox.FillRound(g, pill, S(4), Color.FromArgb(0xFF, 0xF1, 0xCC), Color.FromArgb(0xE8, 0xCF, 0x8A), dashed: false);
                var brown = Color.FromArgb(0x6B, 0x4A, 0x00);
                TextRenderer.DrawText(g, port, _mono!, pill, brown, Line | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, "標準 (3389) から変更", _small!, new Rectangle(pill.Right + S(6), y, valueWidth - w - S(6), S(22)), brown, Line);
            }

            y += S(22) + S(6);
            TextRenderer.DrawText(g, "ユーザー", Font, new Rectangle(labelX, y, S(56), S(22)), Muted, Line);
            TextRenderer.DrawText(g, UserText(h), _mono!, new Rectangle(valueX, y, valueWidth, _userHeight), h.UserName.Length > 0 ? Dark : Muted, Wrap);
        }

        /// <summary>アプリのボタンを作り直す (ホストを選び直したとき・編集したとき)。</summary>
        private void RebuildAppButtons(IReadOnlyList<RemoteAppEntry> apps)
        {
            if (apps.Select(a => (a.Id, a.Title, a.CommandLine)).SequenceEqual(_appButtons.Where(b => b.Tag is RemoteAppEntry).Select(b => b.Tag is RemoteAppEntry a ? (a.Id, a.Title, a.CommandLine) : default)))
            {
                return;
            }

            foreach (var button in _appButtons)
            {
                Controls.Remove(button);
                button.Dispose();
            }

            _appButtons.Clear();
            foreach (var app in apps)
            {
                var button = new Button
                {
                    Text = "▶ " + app.Title,
                    Tag = app.Clone(),
                    AutoSize = false, // 大きさは Relayout で決める (長い名前は幅に合わせて「…」で切る)
                    AutoEllipsis = true,
                    UseMnemonic = false,
                    Cursor = Cursors.Hand,
                };
                var chosen = app.Clone();
                button.Click += (_, _) => AppClicked?.Invoke(this, chosen);
                _appButtons.Add(button);
                Controls.Add(button);
            }

            // アプリを選ばずにつなぐ。タブを閉じた (切断した) あと、接続先で開いたままのアプリの窓を戻すとき用
            if (apps.Count > 0)
            {
                var reconnect = new Button
                {
                    Text = "アプリを選ばずに接続",
                    AutoSize = false,
                    AutoEllipsis = true,
                    UseMnemonic = false,
                    Cursor = Cursors.Hand,
                };
                reconnect.Click += (_, _) => AppOnlyClicked?.Invoke(this, EventArgs.Empty);
                _appButtons.Add(reconnect);
                Controls.Add(reconnect);
            }
        }

        private static string UserText(HostEntry h) => h.UserName.Length > 0 ? h.UserName : "(なし。接続するときに聞かれます)";

        private static string MemoText(HostEntry h) => string.IsNullOrEmpty(h.Notes) ? "(なし)" : h.Notes;

        /// <summary>「09:40 から・1 時間 22 分」。</summary>
        internal static string SinceText(DateTimeOffset since)
        {
            var local = since.ToLocalTime();
            var minutes = Math.Max(0, (int)(DateTimeOffset.Now - since).TotalMinutes);
            var length = minutes >= 60 ? $"{minutes / 60} 時間 {minutes % 60} 分" : $"{minutes} 分";
            return $"{local:HH:mm} から・{length}";
        }

        private void EnsureFonts()
        {
            if (_name is not null)
            {
                return;
            }

            var size = Font.SizeInPoints;
            _name = new Font(Font.FontFamily, size * 1.8f, FontStyle.Bold);
            _mono = new Font("Consolas", size * 1.45f, FontStyle.Bold);
            _monoSmall = new Font("Consolas", size, FontStyle.Regular);
            _tag = new Font(Font.FontFamily, size, FontStyle.Bold);
            _small = new Font(Font.FontFamily, size * 0.9f, FontStyle.Regular);
        }

        private void DisposeFonts()
        {
            _name?.Dispose();
            _mono?.Dispose();
            _monoSmall?.Dispose();
            _tag?.Dispose();
            _small?.Dispose();
            _name = _mono = _monoSmall = _tag = _small = null;
        }
    }

    /// <summary>大きな接続ボタン。1 行目は「web-01 に接続」、2 行目は「ユーザー → 接続先」。接続中は灰色。</summary>
    private sealed class ConnectButton : Button
    {
        private Font? _bold;
        private Font? _mono;

        public ConnectButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Connected { get; set; }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string Title { get; set; } = "";

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string Sub { get; set; } = "";

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Cursor = Connected ? Cursors.Default : Cursors.Hand;
            g.Clear(Parent?.BackColor ?? Color.White);
            var back = Connected ? Color.FromArgb(0xE4, 0xE7, 0xEB) : Color.FromArgb(0x25, 0x63, 0xA8);
            var fore = Connected ? Color.FromArgb(0x4A, 0x58, 0x66) : Color.White;
            HostListBox.FillRound(g, ClientRectangle, LogicalToDeviceUnits(8), back, back, dashed: false);

            _bold ??= new Font(Font.FontFamily, Font.SizeInPoints * 1.15f, FontStyle.Bold);
            _mono ??= new Font("Consolas", Font.SizeInPoints * 0.9f, FontStyle.Regular);
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            var half = Height / 2;
            var pad = LogicalToDeviceUnits(12);
            var title = (Connected ? "" : "▶ ") + Title;
            TextRenderer.DrawText(g, title, _bold, new Rectangle(pad, LogicalToDeviceUnits(4), Width - (pad * 2), half - LogicalToDeviceUnits(2)), fore, flags);
            TextRenderer.DrawText(g, Sub, _mono, new Rectangle(pad, half, Width - (pad * 2), half - LogicalToDeviceUnits(6)), fore, flags);

            if (Focused && ShowFocusCues)
            {
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3), fore, back);
            }
        }

        protected override void OnFontChanged(EventArgs e)
        {
            _bold?.Dispose();
            _mono?.Dispose();
            _bold = _mono = null;
            base.OnFontChanged(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _bold?.Dispose();
                _mono?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
