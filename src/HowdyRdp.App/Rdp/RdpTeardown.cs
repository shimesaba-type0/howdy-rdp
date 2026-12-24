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
/// howdy-rdp を終えるときは、切断の知らせだけを待って、破棄しないままプロセスを終える (破棄しなければ固まらない)。
/// </para>
/// 画面のスレッドごとに 1 つ (製品では 1 つだけ)。
/// </summary>
internal sealed class RdpTeardown
{
    /// <summary>切断の知らせから破棄までの長さ。GitHub の Windows で測ると、1 秒では破棄に数秒かかることがまれにあり、10 秒ではなかった。</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(10);

    /// <summary>これだけ待っても切断の知らせが来なければ、もう来ないものとして破棄する (警告の画面などを残さないため)。</summary>
    private static readonly TimeSpan NoticeLimit = TimeSpan.FromSeconds(60);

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
    private Holder? _holder;

    /// <summary>まだつながっていれば切断し、預かって、あとで破棄する。呼んだところはもう rdp に触らない。</summary>
    /// <param name="reached">
    /// 接続先に届いたか (OnConnected)。届く前なら片付けるものがまだないので、切断の知らせのあとすぐ破棄する。
    /// 接続先の確認の画面 (証明書の警告) は、破棄するまで残るため。
    /// </param>
    public void Take(AxMsRdpClient9NotSafeForScripting rdp, bool reached)
    {
        if (rdp.IsDisposed)
        {
            return;
        }

        if (_holder is null)
        {
            _holder = new Holder { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None };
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
            After(reached ? Settle : TimeSpan.Zero, () => Release(rdp));
            if (Disconnecting == 0)
            {
                _whenDisconnected?.Invoke();
            }
        }

        rdp.OnDisconnected += (_, _) => OnDisconnected();
        rdp.OnFatalError += (_, _) => OnDisconnected();

        // ちょうど届くところで閉じたとき
        rdp.OnConnected += (_, _) => reached = true;
        After(NoticeLimit, OnDisconnected);
        try
        {
            // 閉じるウィンドウと一緒に破棄されないよう、先に移す。大きさは変えない
            Trail.Mark("預かる: 移す");
            rdp.Dock = DockStyle.None;
            rdp.Parent = _holder;
            Trail.Mark("預かる: 切断");
            if (rdp.Connected != 0)
            {
                rdp.Disconnect();
            }

            Trail.Mark("預かる: 切断を頼んだ");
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
            Trail.Mark("破棄");
            rdp.Parent = null;
            rdp.Dispose();
            Trail.Mark("破棄 済");
        }
        catch (Exception ex) when (RdpSessionControl.IsComFailure(ex))
        {
            // もう解放されていた
        }
        finally
        {
            Held--;
        }
    }

    /// <summary>
    /// Windows の終了やサインアウトの知らせで、中のものと一緒に破棄されないフォーム。
    /// (ふつうのフォームは WM_ENDSESSION で自分を破棄する)。
    /// </summary>
    private sealed class Holder : Form
    {
        private const int WmEndSession = 0x0016;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != WmEndSession)
            {
                base.WndProc(ref m);
            }
        }
    }
#endif
}
