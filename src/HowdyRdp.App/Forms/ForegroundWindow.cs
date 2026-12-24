using System.Runtime.InteropServices;

namespace HowdyRdp.App.Forms;

/// <summary>今使っているウィンドウ (ほかのアプリのものも) を覚えて、あとで戻す。</summary>
internal static class ForegroundWindow
{
    public static IntPtr Current => GetForegroundWindow();

    /// <summary>そのウィンドウを前に戻す。もうなければ何もしない。</summary>
    public static void Restore(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && IsWindow(hwnd))
        {
            SetForegroundWindow(hwnd);
        }
    }

    /// <summary>ウィンドウが操作できるか (確かめの画面などを出している間は、ほかのウィンドウは操作できない)。</summary>
    public static bool CanUse(Form form) => form.IsHandleCreated && IsWindowEnabled(form.Handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hWnd);
}
