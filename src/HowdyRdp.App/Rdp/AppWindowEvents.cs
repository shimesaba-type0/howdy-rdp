using System.Runtime.InteropServices;

namespace HowdyRdp.App.Rdp;

/// <summary>
/// このプロセスの窓が動いた・大きさが変わった・出た・隠れたときに知らせる (Windows の WinEvent)。
/// アプリだけ接続で重ねる色の枠を、タイマーを待たずにすぐアプリの窓に合わせるために使う。
/// 知らせは、これを作ったスレッド (画面のスレッド) に届く。
/// </summary>
internal sealed class AppWindowEvents : IDisposable
{
    private const uint EventObjectShow = 0x8002;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WinEventOutOfContext = 0x0000;
    private const int ObjIdWindow = 0;

    private readonly WinEventProc _proc;
    private readonly Action<IntPtr> _changed;
    private IntPtr _hook;

    public AppWindowEvents(Action<IntPtr> changed)
    {
        _changed = changed;
        _proc = OnEvent; // 呼ばれている間に片付けられないよう、持っておく
        try
        {
            _hook = SetWinEventHook(EventObjectShow, EventObjectLocationChange, IntPtr.Zero, _proc, (uint)Environment.ProcessId, 0, WinEventOutOfContext);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // 知らせが来ないだけ (タイマーで合わせる)
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_hook != IntPtr.Zero && hwnd != IntPtr.Zero && idObject == ObjIdWindow && idChild == 0)
        {
            // ここで例外が出ると、Windows から呼ばれているのでアプリごと落ちる。枠はタイマーでも合わせるので、捨てる
            try
            {
                _changed(hwnd);
            }
            catch (Exception)
            {
            }
        }
    }

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
