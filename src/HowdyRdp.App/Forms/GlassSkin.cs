using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace HowdyRdp.App.Forms;

/// <summary>
/// ふつうに描く部品を、すりガラスの上に載せる。部品の描き方は変えない。
/// 部品にはいつもの絵 (白い地) を手元の絵へ描かせ、「白い地」を薄い白に、文字や色はそのままに直してから窓へ写す。
/// うしろが真っ白なら、いつもとまったく同じ見た目になる。
/// </summary>
internal sealed class GlassSkin : NativeWindow, IDisposable
{
    /// <summary>白い地の濃さ (0 = 素通し、1 = いつもの白)。行の下に敷く薄い白。</summary>
    internal const double Veil = 0.55;

    private const int WmPaint = 0x000F;
    private const int WmEraseBackground = 0x0014;
    private const int WmPrintClient = 0x0318;
    private const int WmReflectDrawItem = 0x2000 + 0x002B;
    private const int PrfClient = 0x4;

    private readonly Control _control;
    private bool _printing;

    public GlassSkin(Control control)
    {
        _control = control;
        _control.HandleCreated += OnHandleCreated;
        if (_control.IsHandleCreated)
        {
            AssignHandle(_control.Handle);
            _control.Invalidate();
        }
    }

    public void Dispose()
    {
        _control.HandleCreated -= OnHandleCreated;
        ReleaseHandle();
        if (_control is { IsHandleCreated: true, IsDisposed: false })
        {
            _control.Invalidate();
        }
    }

    private void OnHandleCreated(object? sender, EventArgs e) => AssignHandle(_control.Handle);

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmEraseBackground:
                m.Result = 1;
                return;
            case WmPaint:
                PaintAll();
                m.Result = 0;
                return;
            case WmReflectDrawItem when !_printing && _control is ListBox: // ボタンにも来るが、ボタンはこれでは描かない
                PaintItem(ref m);
                return;
            default:
                base.WndProc(ref m);
                return;
        }
    }

    private void PaintAll()
    {
        var hdc = BeginPaint(Handle, out var paint);
        try
        {
            var size = _control.ClientSize;
            using var buffer = GlassBuffer.Create(hdc, size);
            if (buffer is null)
            {
                return;
            }

            buffer.Fill(_control.BackColor);
            _printing = true;
            try
            {
                var print = Message.Create(Handle, WmPrintClient, buffer.Hdc, PrfClient);
                base.WndProc(ref print);
            }
            finally
            {
                _printing = false;
            }

            var all = new Rectangle(Point.Empty, size);
            buffer.WhiteToGlass(all, Veil);
            buffer.CopyTo(hdc, all);
        }
        finally
        {
            EndPaint(Handle, ref paint);
        }
    }

    /// <summary>一覧は、選ぶ行を変えたとき、WM_PAINT を待たずに行だけを直接描く。その 1 行も同じように直す。</summary>
    private void PaintItem(ref Message m)
    {
        var item = Marshal.PtrToStructure<DrawItem>(m.LParam);
        var bounds = Rectangle.Intersect(
            Rectangle.FromLTRB(item.Left, item.Top, item.Right, item.Bottom),
            new Rectangle(Point.Empty, _control.ClientSize));
        using var buffer = bounds.IsEmpty ? null : GlassBuffer.Create(item.Hdc, _control.ClientSize);
        if (buffer is null)
        {
            m.Result = 1;
            return;
        }

        var window = item.Hdc;
        buffer.Fill(_control.BackColor);
        item.Hdc = buffer.Hdc;
        Marshal.StructureToPtr(item, m.LParam, fDeleteOld: false);
        try
        {
            base.WndProc(ref m);
        }
        finally
        {
            item.Hdc = window;
            Marshal.StructureToPtr(item, m.LParam, fDeleteOld: false);
        }

        buffer.WhiteToGlass(bounds, Veil);
        buffer.CopyTo(window, bounds);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawItem
    {
        public int ControlType;
        public int ControlId;
        public int ItemId;
        public int Action;
        public int State;
        public IntPtr Window;
        public IntPtr Hdc;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr Hdc;
        public int Erase;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Restore;
        public int Update;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Reserved;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct paint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct paint);
}

/// <summary>透明度を持てる、手元の絵 (32 ビットの DIB)。</summary>
internal sealed class GlassBuffer : IDisposable
{
    private const uint SrcCopy = 0x00CC0020;
    private readonly IntPtr _dib;
    private readonly IntPtr _old;
    private readonly IntPtr _bits;
    private readonly Size _size;

    private GlassBuffer(IntPtr hdc, IntPtr dib, IntPtr bits, Size size)
    {
        Hdc = hdc;
        _dib = dib;
        _bits = bits;
        _size = size;
        _old = SelectObject(hdc, dib);
    }

    public IntPtr Hdc { get; }

    public static GlassBuffer? Create(IntPtr like, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            return null;
        }

        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = size.Width,
            Height = -size.Height,
            Planes = 1,
            BitCount = 32,
        };
        var hdc = CreateCompatibleDC(like);
        var dib = CreateDIBSection(like, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (hdc == IntPtr.Zero || dib == IntPtr.Zero)
        {
            DeleteObject(dib);
            DeleteDC(hdc);
            return null;
        }

        return new GlassBuffer(hdc, dib, bits, size);
    }

    /// <summary>同じ画素を、透明度つきで描ける絵として見る。</summary>
    public Bitmap AsBitmap() => new(_size.Width, _size.Height, _size.Width * 4, PixelFormat.Format32bppPArgb, _bits);

    public void Fill(Color color)
    {
        using var g = Graphics.FromHdc(Hdc);
        g.Clear(color);
    }

    /// <summary>
    /// 不透明に描いた絵 (白い地) を、ガラスに載せる絵に直す。
    /// 色を「白い地」と「その上のインク」に分け、地だけを veil の濃さの白にする。はっきりした色は、うしろの色が混ざらないように不透明のまま残す (淡い色は、淡さに応じて少し透ける)。
    /// </summary>
    public void WhiteToGlass(Rectangle area, double veil)
    {
        GdiFlush();
        var row = new int[area.Width];
        for (var y = area.Top; y < area.Bottom; y++)
        {
            var at = _bits + (((y * _size.Width) + area.Left) * 4);
            Marshal.Copy(at, row, 0, row.Length);
            for (var x = 0; x < row.Length; x++)
            {
                // 同じ色が続くことが多いので、前と同じ色なら計算しない
                var c = row[x] & 0xFFFFFF;
                if (c != _lastColor)
                {
                    _lastColor = c;
                    _lastGlass = ToGlass(c, veil);
                }

                row[x] = _lastGlass;
            }

            Marshal.Copy(row, 0, at, row.Length);
        }
    }

    private int _lastColor = -1;
    private int _lastGlass;

    /// <summary>1 画素。掛け算済みの透明度つきの色 (PARGB) を返す。白の上に重ねると、必ず元の色に戻る。</summary>
    internal static int ToGlass(int color, double veil)
    {
        int r = (color >> 16) & 0xFF, g = (color >> 8) & 0xFF, b = color & 0xFF;
        var white = Math.Min(r, Math.Min(g, b));
        var vivid = Math.Clamp(((Math.Max(r, Math.Max(g, b)) - white) / 255.0 - 0.10) / 0.20, 0, 1);
        vivid = vivid * vivid * (3 - (2 * vivid));
        var ground = (int)Math.Round(white * (veil + ((1 - veil) * vivid)));
        var lost = white - ground;
        return ((255 - lost) << 24) | ((r - lost) << 16) | ((g - lost) << 8) | (b - lost);
    }

    public void CopyTo(IntPtr target, Rectangle area) =>
        BitBlt(target, area.Left, area.Top, area.Width, area.Height, Hdc, area.Left, area.Top, SrcCopy);

    public void Dispose()
    {
        SelectObject(Hdc, _old);
        DeleteObject(_dib);
        DeleteDC(Hdc);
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
    private static extern bool GdiFlush();

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
