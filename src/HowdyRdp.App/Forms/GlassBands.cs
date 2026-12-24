using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HowdyRdp.App.Forms;

/// <summary>透明度を持った絵で自分を描ける帯 (ツールバーと下の帯)。</summary>
internal interface IGlassStrip
{
    /// <summary>true の間は、背景を塗らず (うしろのすりガラスを見せて)、文字と枠だけを描く。</summary>
    bool Glass { get; set; }
}

/// <summary>
/// [試作] ホスト一覧の上下の帯だけを、すりガラス (Windows 11 のアクリル) にする。
/// <list type="bullet">
/// <item>窓のうしろに敷く素材を DWM に頼み (22H2 = 22621 から)、窓の枠を上下の帯の分だけ中へ広げる。間の一覧と詳細は不透明のまま。</item>
/// <item>ほかの窓が前に出ているとき、「透明効果」が切のとき、バッテリー節約のときは、Windows が単色に戻す。</item>
/// <item>頼めないとき (古い Windows、ハイ コントラスト) は、いつもの帯のまま。</item>
/// </list>
/// </summary>
internal sealed class GlassBands : IDisposable
{
    private const int DwmwaSystemBackdropType = 38;
    private const int BackdropAuto = 0;
    private const int BackdropAcrylic = 3;
    private const int GwlExStyle = -20;
    private const long WsExLayered = 0x00080000;
    private const uint LwaAlpha = 0x2;

    private readonly Form _form;
    private readonly ToolStrip _top;
    private readonly ToolStrip _bottom;
    private readonly Control _opaque;
    private bool _enabled = true;

    /// <param name="opaque">帯の上に載っているふつうの部品 (検索の欄)。ガラスの上でも不透明のままにする。</param>
    public GlassBands(Form form, ToolStrip top, ToolStrip bottom, Control opaque)
    {
        _form = form;
        _top = top;
        _bottom = bottom;
        _opaque = opaque;
        _form.HandleCreated += OnChanged;
        _opaque.HandleCreated += OnChanged;
        _top.SizeChanged += OnChanged;
        _bottom.SizeChanged += OnChanged;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    /// <summary>今すりガラスにできているか。</summary>
    public bool Active { get; private set; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            Apply();
        }
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

    private void OnChanged(object? sender, EventArgs e) => Apply();

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_form.IsHandleCreated && !_form.IsDisposed)
        {
            _form.BeginInvoke(Apply);
        }
    }

    private void Apply()
    {
        if (!_form.IsHandleCreated || _form.IsDisposed)
        {
            return;
        }

        var wanted = _enabled && !SystemInformation.HighContrast && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
        Active = wanted && TrySet(BackdropAcrylic, _top.Height, _bottom.Height);
        if (!Active && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            TrySet(BackdropAuto, 0, 0);
        }

        ((IGlassStrip)_top).Glass = Active;
        ((IGlassStrip)_bottom).Glass = Active;
        KeepOpaque(Active);
    }

    private bool TrySet(int backdrop, int top, int bottom)
    {
        try
        {
            var margins = new Margins { Top = top, Bottom = bottom };
            return DwmSetWindowAttribute(_form.Handle, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) >= 0
                && DwmExtendFrameIntoClientArea(_form.Handle, ref margins) >= 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// ふつうの部品は透明度を書かずに描くので、ガラスの上では文字が抜けてしまう。
    /// 部品だけを別の層 (不透明 100%) にして、今までどおりに見せる。
    /// </summary>
    private void KeepOpaque(bool layered)
    {
        if (!_opaque.IsHandleCreated)
        {
            return;
        }

        var style = GetWindowLongPtr(_opaque.Handle, GwlExStyle).ToInt64();
        var next = layered ? style | WsExLayered : style & ~WsExLayered;
        if (next == style)
        {
            return;
        }

        SetWindowLongPtr(_opaque.Handle, GwlExStyle, new IntPtr(next));
        if (layered)
        {
            SetLayeredWindowAttributes(_opaque.Handle, 0, 255, LwaAlpha);
        }

        _opaque.Invalidate();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
}

internal sealed class GlassToolStrip : ToolStrip, IGlassStrip
{
    private bool _glass;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Glass
    {
        get => _glass;
        set
        {
            if (_glass != value)
            {
                _glass = value;
                // ガラスのときは自分の絵をそのまま写す。WinForms の二重バッファーを通すと、透明度が消える
                SetStyle(ControlStyles.OptimizedDoubleBuffer, !value);
                Invalidate();
            }
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (!_glass)
        {
            base.OnPaintBackground(e);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_glass)
        {
            GlassPainter.Paint(e.Graphics, this);
        }
        else
        {
            base.OnPaint(e);
        }
    }
}

internal sealed class GlassStatusStrip : StatusStrip, IGlassStrip
{
    private bool _glass;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Glass
    {
        get => _glass;
        set
        {
            if (_glass != value)
            {
                _glass = value;
                SetStyle(ControlStyles.OptimizedDoubleBuffer, !value);
                Invalidate();
            }
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (!_glass)
        {
            base.OnPaintBackground(e);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_glass)
        {
            GlassPainter.Paint(e.Graphics, this);
        }
        else
        {
            base.OnPaint(e);
        }
    }
}

/// <summary>帯の部品を、透明度つきの絵に描いてから窓へ写す。GDI の文字は透明度を消すので、GDI+ で描く。</summary>
internal static class GlassPainter
{
    private const uint SrcCopy = 0x00CC0020;

    public static void Paint(Graphics target, ToolStrip strip)
    {
        var size = strip.ClientSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        var hdc = target.GetHdc();
        try
        {
            var memory = CreateCompatibleDC(hdc);
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = size.Width,
                Height = -size.Height,
                Planes = 1,
                BitCount = 32,
            };
            var dib = CreateDIBSection(hdc, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (memory == IntPtr.Zero || dib == IntPtr.Zero)
            {
                DeleteObject(dib);
                DeleteDC(memory);
                return;
            }

            var old = SelectObject(memory, dib);
            try
            {
                using (var bitmap = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, bits))
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    DrawItems(g, strip);
                    g.Flush(FlushIntention.Sync);
                }

                BitBlt(hdc, 0, 0, size.Width, size.Height, memory, 0, 0, SrcCopy);
            }
            finally
            {
                SelectObject(memory, old);
                DeleteObject(dib);
                DeleteDC(memory);
            }
        }
        finally
        {
            target.ReleaseHdc(hdc);
        }
    }

    private static void DrawItems(Graphics g, ToolStrip strip)
    {
        foreach (ToolStripItem item in strip.Items)
        {
            if (item.Available && item.Placement == ToolStripItemPlacement.Main)
            {
                DrawItem(g, strip, item);
            }
        }

        if (strip.CanOverflow && strip.OverflowButton is { Visible: true } more)
        {
            DrawBack(g, strip, more, isChecked: false);
            DrawArrow(g, strip, new Point(more.Bounds.Left + (more.Bounds.Width / 2), more.Bounds.Top + (more.Bounds.Height / 2)));
        }

        if (strip is StatusStrip { SizingGrip: true } status && status.FindForm()?.WindowState != FormWindowState.Maximized)
        {
            DrawGrip(g, status);
        }
    }

    private static void DrawItem(Graphics g, ToolStrip strip, ToolStripItem item)
    {
        var b = item.Bounds;
        switch (item)
        {
            case ToolStripControlHost:
                return; // 本物の部品が自分で描く
            case ToolStripSeparator:
                using (var pen = new Pen(Color.FromArgb(70, 0, 0, 0)))
                {
                    var x = b.Left + (b.Width / 2);
                    var inset = strip.LogicalToDeviceUnits(4);
                    g.DrawLine(pen, x, b.Top + inset, x, b.Bottom - inset);
                }

                return;
            case ToolStripStatusLabel label:
                if (label.BorderSides != ToolStripStatusLabelBorderSides.None)
                {
                    using var pen = new Pen(Color.FromArgb(70, 0, 0, 0));
                    g.SmoothingMode = SmoothingMode.None;
                    g.DrawRectangle(pen, b.Left, b.Top, b.Width - 1, b.Height - 1);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                }

                DrawText(g, label, Rectangle.Inflate(b, -strip.LogicalToDeviceUnits(2), 0), label.TextAlign, trim: true);
                return;
            case ToolStripDropDownButton:
                DrawBack(g, strip, item, isChecked: false);
                var arrow = strip.LogicalToDeviceUnits(12);
                DrawText(g, item, b with { Width = b.Width - arrow }, ContentAlignment.MiddleCenter, trim: false);
                DrawArrow(g, strip, new Point(b.Right - (arrow / 2) - 1, b.Top + (b.Height / 2)));
                return;
            default:
                DrawBack(g, strip, item, item is ToolStripButton { Checked: true });
                DrawText(g, item, b, ContentAlignment.MiddleCenter, trim: false);
                return;
        }
    }

    private static void DrawBack(Graphics g, ToolStrip strip, ToolStripItem item, bool isChecked)
    {
        if (!item.Enabled || (!item.Selected && !item.Pressed && !isChecked))
        {
            return;
        }

        var r = new RectangleF(item.Bounds.Left + 0.5f, item.Bounds.Top + 0.5f, item.Bounds.Width - 1, item.Bounds.Height - 1);
        var d = strip.LogicalToDeviceUnits(8);
        using var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var fill = new SolidBrush(item.Pressed ? Color.FromArgb(46, 0, 0, 0) : item.Selected ? Color.FromArgb(26, 0, 0, 0) : Color.FromArgb(120, 255, 255, 255));
        using var pen = new Pen(Color.FromArgb(60, 0, 0, 0));
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
    }

    private static void DrawText(Graphics g, ToolStripItem item, Rectangle bounds, ContentAlignment align, bool trim)
    {
        if (string.IsNullOrEmpty(item.Text))
        {
            return;
        }

        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            HotkeyPrefix = HotkeyPrefix.Hide, // && は & 1 つに
            LineAlignment = StringAlignment.Center,
            Alignment = align switch
            {
                ContentAlignment.MiddleLeft => StringAlignment.Near,
                ContentAlignment.MiddleRight => StringAlignment.Far,
                _ => StringAlignment.Center,
            },
            Trimming = trim ? StringTrimming.EllipsisCharacter : StringTrimming.None,
            FormatFlags = trim ? StringFormatFlags.NoWrap : StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
        };
        using var brush = new SolidBrush(item.Enabled ? Color.FromArgb(255, item.ForeColor) : Color.FromArgb(120, 0, 0, 0));
        g.DrawString(item.Text, item.Font, brush, bounds, format);
    }

    private static void DrawArrow(Graphics g, ToolStrip strip, Point center)
    {
        var s = strip.LogicalToDeviceUnits(3);
        using var brush = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
        g.FillPolygon(brush, [new Point(center.X - s, center.Y - (s / 2)), new Point(center.X + s, center.Y - (s / 2)), new Point(center.X, center.Y + s - (s / 2))]);
    }

    private static void DrawGrip(Graphics g, StatusStrip strip)
    {
        var step = strip.LogicalToDeviceUnits(4);
        var dot = strip.LogicalToDeviceUnits(2);
        using var brush = new SolidBrush(Color.FromArgb(90, 0, 0, 0));
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column <= row; column++)
            {
                g.FillRectangle(brush, strip.ClientSize.Width - ((column + 1) * step), strip.ClientSize.Height - ((3 - row) * step), dot, dot);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ColorsUsed;
        public int ColorsImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr handle);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
