using System.Runtime.InteropServices;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// ウィンドウのタイトル バーと枠の色 (Windows 11 の DWM の機能)。
/// Windows 10 では何も起きない (帯とタブの色だけになる)。
/// </summary>
internal static class WindowFrame
{
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const int DwmwaWindowCornerPreference = 33;
    private const uint DwmwcpRound = 2;
    private const uint DwmwaColorDefault = 0xFFFFFFFF;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    /// <summary>色 ("#RRGGBB") を付ける。null なら Windows の既定に戻す。</summary>
    public static void SetColor(Form form, string? hex)
    {
        if (form.IsHandleCreated)
        {
            SetColor(form.Handle, hex);
        }
    }

    /// <summary>窓の handle で色を付ける。null なら既定に戻す。</summary>
    public static void SetColor(IntPtr hwnd, string? hex)
    {
        if (hwnd == IntPtr.Zero || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        var rgb = HostColors.ToRgb(hex);
        var caption = rgb is { } c ? ColorRef(c.R, c.G, c.B) : DwmwaColorDefault;
        var text = rgb is null ? DwmwaColorDefault : HostColors.PrefersWhiteText(hex) ? ColorRef(255, 255, 255) : ColorRef(0x20, 0x21, 0x24);
        try
        {
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(uint));
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref caption, sizeof(uint));
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 色が付かないだけ
        }
    }

    /// <summary>枠のないウィンドウの角を、ほかのウィンドウと同じように丸くする。</summary>
    public static void RoundCorners(Form form)
    {
        if (!form.IsHandleCreated || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        var round = DwmwcpRound;
        try
        {
            DwmSetWindowAttribute(form.Handle, DwmwaWindowCornerPreference, ref round, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 角が四角いだけ
        }
    }

    private static uint ColorRef(int r, int g, int b) => (uint)(r | (g << 8) | (b << 16));
}
