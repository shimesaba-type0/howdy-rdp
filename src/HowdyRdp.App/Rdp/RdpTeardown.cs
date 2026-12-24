#if !NO_RDP_COM
using AxMSTSCLib;
#endif

namespace HowdyRdp.App.Rdp;

/// <summary>
/// 閉じた接続の RDP コントロールを、切断が終わるまで見えないところで預かり、終わってから破棄する。
/// <para>
/// Disconnect は頼むだけですぐ戻り、切断が終わると OnDisconnected が届く。終わる前に破棄すると、RDP コントロールは
/// 自分のスレッドが片付くのを画面のスレッドで待つ。そのスレッドが画面のスレッドの返事を待っていると、
/// どちらも進まず howdy-rdp が固まる。だから、画面を動かしたまま OnDisconnected を待つ。
/// </para>
/// 画面のスレッドごとに 1 つ (製品では 1 つだけ)。
/// </summary>
internal sealed class RdpTeardown
{
    /// <summary>これだけ待っても切断が終わらなければ、howdy-rdp を終えるときにもう待たない。</summary>
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(10);

    [ThreadStatic]
    private static RdpTeardown? _current;

    private Action? _whenDone;
    private System.Windows.Forms.Timer? _exitTimer;

    public static RdpTeardown Current => _current ??= new RdpTeardown();

    /// <summary>切断が終わるのを待っている数。</summary>
    public int Count { get; private set; }

    /// <summary>
    /// 切断が全部終わったら done を呼ぶ (待つものがなければ、すぐ呼ぶ)。howdy-rdp を終えるときに使う。
    /// 終わらない切断があれば、しばらく待ってから giveUp を呼ぶ (残ったまま画面のスレッドを終えると、破棄で固まるため)。
    /// </summary>
    public void WhenDone(Action done, Action giveUp)
    {
        if (Count == 0)
        {
            DisposeHolder();
            done();
            return;
        }

        _whenDone = done;
        _exitTimer = new System.Windows.Forms.Timer { Interval = (int)ExitLimit.TotalMilliseconds };
        _exitTimer.Tick += (_, _) =>
        {
            _exitTimer?.Dispose();
            _exitTimer = null;
            _whenDone = null;
            giveUp();
        };
        _exitTimer.Start();
    }

    private void Finished()
    {
        Count--;
        if (Count == 0 && _whenDone is { } done)
        {
            _whenDone = null;
            _exitTimer?.Dispose();
            _exitTimer = null;
            DisposeHolder();
            done();
        }
    }

#if NO_RDP_COM
    private static void DisposeHolder()
    {
    }
#else
    /// <summary>預かる場所。一度も表示しない。</summary>
    private Form? _holder;

    /// <summary>切断を頼み、終わったら破棄する。呼んだところはもう rdp に触らない。</summary>
    public void DisconnectThenDispose(AxMsRdpClient9NotSafeForScripting rdp)
    {
        if (_holder is null)
        {
            _holder = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None };
            _ = _holder.Handle;
        }

        var holder = _holder;
        var ended = false;
        Count++;

        void End()
        {
            if (ended)
            {
                return;
            }

            ended = true;

            // RDP コントロールの知らせの中では破棄できないので、戻ってから
            holder.BeginInvoke(() =>
            {
                Release(rdp);
                Finished();
            });
        }

        rdp.OnDisconnected += (_, _) => End();
        try
        {
            // 閉じるウィンドウと一緒に破棄されないよう、先に移す。大きさは変えない (変えるとリモートへ送ろうとする)
            rdp.Dock = DockStyle.None;
            rdp.Parent = holder;
            rdp.Disconnect();
            if (rdp.Connected == 0)
            {
                End();
            }
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
            End();
        }
    }

    /// <summary>つながっていない RDP コントロールを破棄する。すでに解放されていても例外は外に出さない。</summary>
    public static void Release(AxMsRdpClient9NotSafeForScripting rdp)
    {
        try
        {
            rdp.Parent = null;
            rdp.Dispose();
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
        }
    }

    private void DisposeHolder()
    {
        _holder?.Dispose();
        _holder = null;
    }
#endif
}
