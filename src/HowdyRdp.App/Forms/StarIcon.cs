using System.Drawing.Drawing2D;

namespace HowdyRdp.App.Forms;

/// <summary>お気に入りの星。ツリー・ホスト一覧・右クリックメニューで同じ形を描く。</summary>
internal static class StarIcon
{
    private static readonly Color Fill = Color.FromArgb(0xE0, 0xA1, 0x00);
    private static readonly Color Line = Color.FromArgb(0xB9, 0x85, 0x00);
    private static readonly Color EmptyLine = Color.FromArgb(0x66, 0x66, 0x66);

    // メニューの絵は 1 度だけ作って使い回す (メニューの側で 16 px に縮む)
    private static Bitmap? _on;
    private static Bitmap? _off;

    /// <summary>メニューの項目に付ける絵。お気に入りなら塗った星、そうでなければ枠だけの星。</summary>
    public static Image ForMenu(bool favorite) => favorite ? (_on ??= Create(true)) : (_off ??= Create(false));

    public static void Draw(Graphics g, RectangleF bounds, bool filled)
    {
        var points = new PointF[10];
        var cx = bounds.Left + (bounds.Width / 2);
        var cy = bounds.Top + (bounds.Height / 2);
        for (var i = 0; i < points.Length; i++)
        {
            var angle = (-Math.PI / 2) + (i * Math.PI / 5);
            var r = bounds.Width / 2 * (i % 2 == 0 ? 1.0 : 0.45);
            points[i] = new PointF((float)(cx + (r * Math.Cos(angle))), (float)(cy + (r * Math.Sin(angle))));
        }

        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(filled ? Fill : Color.White))
        {
            g.FillPolygon(brush, points);
        }

        using (var pen = new Pen(filled ? Line : EmptyLine, Math.Max(1f, bounds.Width / 14f)) { LineJoin = LineJoin.Round })
        {
            g.DrawPolygon(pen, points);
        }

        g.SmoothingMode = mode;
    }

    private static Bitmap Create(bool filled)
    {
        var image = new Bitmap(32, 32);
        using var g = Graphics.FromImage(image);
        Draw(g, new RectangleF(2, 2, 28, 28), filled);
        return image;
    }
}
