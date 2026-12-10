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

    /// <summary>
    /// メソッドの vtable 上の位置。型ライブラリから作ったインターフェイスは、継承元のメソッドも含めて
    /// vtable の順にメソッドを並べるので、宣言順 (MetadataToken 順) の位置に IUnknown の 3 つ
    /// (IDispatch 系なら 7 つ) を足せばよい。
    /// </summary>
    private static int VtableSlot(Type type, string name)
    {
        var methods = type
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .OrderBy(m => m.MetadataToken)
            .ToList();
        var index = methods.FindIndex(m => m.Name == name);
        if (index < 0)
        {
            return -1;
        }

        var kind = type.GetCustomAttributes(typeof(InterfaceTypeAttribute), false)
            .OfType<InterfaceTypeAttribute>()
            .FirstOrDefault()?.Value ?? ComInterfaceType.InterfaceIsDual;
        return (kind == ComInterfaceType.InterfaceIsIUnknown ? 3 : 7) + index;
    }

    public static bool Send(object? ocx, int[] keyData, short[] keyUp)
    {
        if (ocx is null)
        {
            return false;
        }

        var type = typeof(IMsRdpClientNonScriptable);
        var slot = VtableSlot(type, nameof(IMsRdpClientNonScriptable.SendKeys));
        if (slot < 0)
        {
            return false;
        }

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
