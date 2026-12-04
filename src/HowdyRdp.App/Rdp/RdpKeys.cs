using System.Runtime.InteropServices;
#if !NO_RDP_COM
using MSTSCLib;
#endif

namespace HowdyRdp.App.Rdp;

/// <summary>
/// IMsRdpClientNonScriptable.SendKeys を呼ぶ。
/// 型ライブラリから作った定義では配列を渡せない (VARIANT_BOOL の配列が 1 個ぶんしか渡らない) ので、
/// 同じメソッドを関数ポインターで直接呼ぶ。メソッドの位置は型ライブラリの定義から求める。
/// </summary>
internal static class RdpKeys
{
    // スキャンコード
    public const int Ctrl = 0x1D;
    public const int Alt = 0x38;
    public const int Shift = 0x2A;
    public const int Delete = 0x53;
    public const int End = 0x4F;
    public const int Escape = 0x01;
    public const int Tab = 0x0F;

#if !NO_RDP_COM
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SendKeysFn(IntPtr self, int numKeys, short[] keyUp, int[] keyData);

    public static bool Send(object? ocx, int[] keyData, short[] keyUp)
    {
        if (ocx is null)
        {
            return false;
        }

        var type = typeof(IMsRdpClientNonScriptable);
        var method = type.GetMethod(nameof(IMsRdpClientNonScriptable.SendKeys));
        if (method is null)
        {
            return false;
        }

        var slot = Marshal.GetComSlotForMethodInfo(method);
        var unknown = Marshal.GetIUnknownForObject(ocx);
        try
        {
            var iid = type.GUID;
            if (Marshal.QueryInterface(unknown, in iid, out var itf) < 0 || itf == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                var vtable = Marshal.ReadIntPtr(itf);
                var fn = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
                var send = Marshal.GetDelegateForFunctionPointer<SendKeysFn>(fn);
                return send(itf, keyData.Length, keyUp, keyData) >= 0;
            }
            finally
            {
                Marshal.Release(itf);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }
#endif
}
