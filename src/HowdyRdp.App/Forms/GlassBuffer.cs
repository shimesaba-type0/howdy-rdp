using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace HowdyRdp.App.Forms;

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
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
