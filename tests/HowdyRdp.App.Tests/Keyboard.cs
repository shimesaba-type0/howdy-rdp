using System.Runtime.InteropServices;

namespace HowdyRdp.App.Tests;

/// <summary>本物のキーボードと同じところ (SendInput) からキーを打つ。</summary>
internal static class Keyboard
{
    /// <summary>キーを順に押し、逆の順に離す (Ctrl + Alt + G なら ControlKey, Menu, G)。</summary>
    public static async Task PressAsync(params Keys[] keys)
    {
        foreach (var key in keys)
        {
            Send(key, up: false);
            await Task.Delay(30);
        }

        foreach (var key in keys.Reverse())
        {
            Send(key, up: true);
            await Task.Delay(30);
        }

        await Task.Delay(150);
    }

    /// <summary>文字を打つ。</summary>
    public static async Task TypeAsync(string text)
    {
        foreach (var c in text)
        {
            Send(new KeyboardInput { Scan = c, Flags = KeyUnicode });
            Send(new KeyboardInput { Scan = c, Flags = KeyUnicode | KeyUp });
            await Task.Delay(15);
        }

        await Task.Delay(150);
    }

    private static void Send(Keys key, bool up)
    {
        // Win キーと矢印などは「拡張キー」。リモートへはキーの場所 (スキャンコード) で伝わるので、それも入れる
        var extended = key is Keys.LWin or Keys.RWin or Keys.Delete or Keys.Insert or Keys.Home or Keys.End or Keys.Up or Keys.Down or Keys.Left or Keys.Right;
        Send(new KeyboardInput
        {
            Key = (ushort)key,
            Scan = (ushort)MapVirtualKey((uint)key, 0),
            Flags = (extended ? KeyExtended : 0) | (up ? KeyUp : 0),
        });
    }

    private static void Send(KeyboardInput key)
    {
        var input = new Input { Type = 1, Keyboard = key };
        if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1)
        {
            throw new System.ComponentModel.Win32Exception();
        }
    }

    private const uint KeyExtended = 0x0001;
    private const uint KeyUp = 0x0002;
    private const uint KeyUnicode = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr Extra;
    }

    /// <summary>INPUT。中のいちばん大きいもの (MOUSEINPUT) に合わせた大きさにする。</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(8)]
        public KeyboardInput Keyboard;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint type);
}
