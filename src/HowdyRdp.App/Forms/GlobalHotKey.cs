using System.Runtime.InteropServices;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// どのアプリを使っていても効くショートカットの登録 (Windows の RegisterHotKey)。
/// 押されると、登録したウィンドウに <see cref="WmHotKey"/> が届く。
/// </summary>
internal static class GlobalHotKey
{
    public const int WmHotKey = 0x0312;

    private const int Id = 1;
    private const int TestId = 2;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    /// <summary>登録する (前のものは外す)。ほかのアプリが使っているキーなら false。</summary>
    public static bool Register(IntPtr window, HotKey key)
    {
        Unregister(window);
        return RegisterHotKey(window, Id, ModifiersOf(key), (uint)key.Key);
    }

    public static void Unregister(IntPtr window) => UnregisterHotKey(window, Id);

    /// <summary>登録できるキーか試す (すぐ外す)。自分が登録しているキーは、先に外しておくこと。</summary>
    public static bool CanRegister(IntPtr window, HotKey key)
    {
        if (!RegisterHotKey(window, TestId, ModifiersOf(key), (uint)key.Key))
        {
            return false;
        }

        UnregisterHotKey(window, TestId);
        return true;
    }

    public static bool IsPressed(in Message m) => m.Msg == WmHotKey && m.WParam == Id;

    private static uint ModifiersOf(HotKey key) =>
        ModNoRepeat | (key.Win ? ModWin : 0) | (key.Ctrl ? ModControl : 0) | (key.Alt ? ModAlt : 0) | (key.Shift ? ModShift : 0);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
