#if !NO_RDP_COM
using AxMSTSCLib;
#endif

namespace HowdyRdp.App.Rdp;

/// <summary>
/// 閉じた接続の RDP コントロールを、見えないところでしばらく預かってから破棄する。
/// <para>
/// RDP コントロールは切断のあとも、自分のスレッドで片付け (画面の受け取りを終える・アプリの窓を消す など) を続ける。
/// その途中で破棄すると、RDP コントロールは画面のスレッドを止めて片付けを待つ。片付けのほうも、画面のスレッドの返事や、
/// 破棄する側が持っているロックを待つことがあり、そうなるとどちらも進まず、howdy-rdp が固まったままになる。
/// </para>
/// <para>
/// だから、画面を動かしたまま切断の知らせ (OnDisconnected) を待ち、そのあとの片付けの時間もおいてから破棄する。
/// 片付けが終わったという知らせは RDP コントロールにないので、時間は長めに取る。
/// howdy-rdp を終えるときは、待たずに、破棄しないままプロセスを終える (破棄しなければ固まらない)。
/// </para>
/// 画面のスレッドごとに 1 つ (製品では 1 つだけ)。
/// </summary>
internal sealed class RdpTeardown
{
    /// <summary>切断の知らせから破棄までの長さ。片付けはふつう 1 秒もかからない。</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(int.TryParse(Environment.GetEnvironmentVariable("HOWDY_HOLD_MS"), out var ms) ? ms : 10000);

    /// <summary>howdy-rdp を終えるとき、切断の知らせを待つ長さ。</summary>
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(5);

    [ThreadStatic]
    private static RdpTeardown? _current;

    private Action? _whenDisconnected;

    public static RdpTeardown Current => _current ??= new RdpTeardown();

    /// <summary>切断の知らせを待っている数。</summary>
    public int Disconnecting { get; private set; }

    /// <summary>預かっている数 (切断の知らせを待っているものと、破棄を待っているもの)。</summary>
    public int Held { get; private set; }

    /// <summary>
    /// howdy-rdp を終える。預かっているものがなければ exitThread で、ふつうに終える。
    /// あれば、切断の知らせだけを待ってから、破棄しないままプロセスを終える。
    /// </summary>
    public void Quit(Action exitThread)
    {
        if (Held == 0)
        {
            exitThread();
            return;
        }

        static void EndProcess() => Environment.Exit(0);
        if (Disconnecting == 0)
        {
            EndProcess();
            return;
        }

        _whenDisconnected = EndProcess;
        After(ExitLimit, EndProcess);
    }

    private static void After(TimeSpan delay, Action action)
    {
        var timer = new System.Windows.Forms.Timer { Interval = Math.Max(1, (int)delay.TotalMilliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Dispose();
            action();
        };
        timer.Start();
    }

#if !NO_RDP_COM
    /// <summary>預かる場所。一度も表示しない。</summary>
    private Form? _holder;

    /// <summary>まだつながっていれば切断し、預かって、あとで破棄する。呼んだところはもう rdp に触らない。</summary>
    public void Take(AxMsRdpClient9NotSafeForScripting rdp)
    {
        if (rdp.IsDisposed)
        {
            return;
        }

        if (_holder is null)
        {
            _holder = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None };
            _ = _holder.Handle;
        }

        Held++;
        Disconnecting++;
        var disconnected = false;

        void OnDisconnected()
        {
            if (disconnected)
            {
                return;
            }

            disconnected = true;
            Disconnecting--;
            After(Settle, () => Release(rdp));
            if (Disconnecting == 0)
            {
                _whenDisconnected?.Invoke();
            }
        }

        rdp.OnDisconnected += (_, _) => OnDisconnected();
        try
        {
            // 閉じるウィンドウと一緒に破棄されないよう、先に移す。大きさは変えない
            rdp.Dock = DockStyle.None;
            rdp.Parent = _holder;
            if (rdp.Connected != 0)
            {
                rdp.Disconnect();
            }

            if (rdp.Connected == 0)
            {
                OnDisconnected();
            }
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
            OnDisconnected();
        }
    }

    private void Release(AxMsRdpClient9NotSafeForScripting rdp)
    {
        try
        {
            rdp.Parent = null;
            rdp.Dispose();
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
            // もう解放されていた
        }

        Held--;
    }
#endif
}
