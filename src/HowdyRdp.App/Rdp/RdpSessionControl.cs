using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;
#if !NO_RDP_COM
using AxMSTSCLib;
using MSTSCLib;
#endif

namespace HowdyRdp.App.Rdp;

/// <summary>
/// 1 つの RDP セッション。Windows 標準の RDP ActiveX (MsRdpClient9NotSafeForScripting) を埋め込む。
/// パスワードはコントロールに直接渡し、Windows の資格情報マネージャーには書かない。
/// アプリだけ接続 (RemoteApp) のときは、アプリが手元のデスクトップに別の窓で出る。
/// コントロールの中は黒いままなので、その上に「開いたアプリ」と「アプリを開く」「サインアウト」の画面を重ねる。
/// </summary>
internal sealed class RdpSessionControl : UserControl
{
    private readonly Label _overlay;
    private readonly Button _reconnectButton;
    private readonly Button _editButton;
    private readonly Button _closeButton;
    private bool _closed;

    /// <summary>リサイズが落ち着いてから、リモートの解像度を合わせるためのタイマー。</summary>
    private readonly System.Windows.Forms.Timer _resizeTimer = new() { Interval = 400 };
    private (Size Size, int Dpi) _lastRemote;

    /// <summary>アプリだけ接続の画面 (黒いコントロールの上に重ねる)。デスクトップの接続では使わない。</summary>
    private readonly AppOnlyPanel? _appPanel;

    /// <summary>つながったら開くアプリ (接続中に頼まれたもの)。</summary>
    private readonly List<RemoteAppEntry> _pendingApps = [];

    /// <summary>この接続で開いたアプリの名前 (開いた順)。</summary>
    private readonly List<string> _openedApps = [];

    /// <summary>ServerStartProgram を呼んで、結果を待っているアプリ (呼んだ順)。</summary>
    private readonly Queue<RemoteAppEntry> _launching = new();

    /// <summary>接続先に届いた (アプリを開ける)。</summary>
    private bool _reached;

#if !NO_RDP_COM
    private AxMsRdpClient9NotSafeForScripting? _rdp;

    /// <summary>接続を始める前から出ていた窓 (警告を探すときに除く)。</summary>
    private IReadOnlySet<IntPtr> _windowsBefore = new HashSet<IntPtr>();

    /// <summary>接続先の確認の警告を前に出している最中なら、その処理。</summary>
    private RdpWarningFocus? _warningFocus;
#endif

    public RdpSessionControl(HostEntry host, RdpOptions options, bool appOnly = false)
    {
        Host = host;
        Options = options;
        IsAppOnly = appOnly;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(32, 32, 36);

        _overlay = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.FontFamily, 11f),
            Visible = false,
        };
        _reconnectButton = new Button
        {
            Text = "再接続",
            AutoSize = true,
            Visible = false,
            BackColor = SystemColors.Control,
        };
        _reconnectButton.Click += (_, _) => ReconnectRequested?.Invoke(this, EventArgs.Empty);
        _editButton = new Button
        {
            Text = "ホストの設定を編集",
            AutoSize = true,
            Visible = false,
            BackColor = SystemColors.Control,
        };
        _editButton.Click += (_, _) => EditHostRequested?.Invoke(this, EventArgs.Empty);
        _closeButton = new Button
        {
            Text = "閉じる",
            AutoSize = true,
            Visible = false,
            BackColor = SystemColors.Control,
        };

        // ボタンの中から自分のタブを破棄しないよう、クリックの処理が終わってから閉じる
        _closeButton.Click += (_, _) => BeginInvoke(() => CloseRequested?.Invoke(this, EventArgs.Empty));
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer.Stop();
#if !NO_RDP_COM
            UpdateRemoteSize();
#endif
        };
        Controls.Add(_reconnectButton);
        Controls.Add(_editButton);
        Controls.Add(_closeButton);
        Controls.Add(_overlay);

        if (appOnly)
        {
            _appPanel = new AppOnlyPanel { Visible = false };
            _appPanel.OpenRequested += (_, app) => OpenApp(app);
            _appPanel.SignOutRequested += (_, _) => SignOut();
            _appPanel.DisconnectRequested += (_, _) => BeginInvoke(() => CloseRequested?.Invoke(this, EventArgs.Empty));
            _appPanel.AppsMenuOpening = () => Host.Apps;
            Controls.Add(_appPanel);
        }
    }

    /// <summary>アプリだけ接続 (RemoteApp)。アプリは手元のデスクトップに別の窓で出る。</summary>
    public bool IsAppOnly { get; }

    /// <summary>タブやバーに出す名前。アプリだけ接続なら「(アプリ)」を付ける。</summary>
    public string TabTitle => IsAppOnly ? $"{Host.Title} (アプリ)" : Host.Title;

    /// <summary>
    /// ウィンドウを開くときの中身の大きさ。デスクトップはリモートの画面の大きさ。
    /// アプリだけ接続は、アプリが別の窓で出るので、開いたアプリなどを出す小さな画面の大きさ。
    /// </summary>
    public Size WindowContentSize => IsAppOnly
        ? new Size(LogicalToDeviceUnits(560), LogicalToDeviceUnits(340))
        : DesktopSize;

    /// <summary>この接続で開いたアプリの名前 (開いた順)。</summary>
    public IReadOnlyList<string> OpenedApps => _openedApps;

    /// <summary>アプリを開いた結果が届いた (アプリだけ接続)。</summary>
    public event EventHandler<RemoteAppResultEventArgs>? AppResult;

    /// <summary>
    /// アプリを開く (アプリだけ接続のときだけ)。接続先に届く前なら、届いてから開く。
    /// 結果は <see cref="AppResult"/> で届く。
    /// </summary>
    public void OpenApp(RemoteAppEntry app)
    {
        if (!IsAppOnly || _closed || IsDisposed)
        {
            return;
        }

        app = app.Clone();
#if NO_RDP_COM
        _pendingApps.Add(app);
#else
        if (_rdp is { } rdp && _reached)
        {
            StartProgram(rdp, app);
        }
        else
        {
            _pendingApps.Add(app);
        }
#endif
    }

    /// <summary>
    /// アプリを選ばずにつないだとき、接続先で開いたままのアプリの窓を手元に戻す (アプリだけ接続)。
    /// 接続先で何か 1 つ開くまで窓が戻ってこないので、窓を出さずにすぐ終わるものを開く。
    /// </summary>
    public void ResumeApps() => OpenApp(RemoteAppPresets.Resume);

    /// <summary>
    /// 接続先でサインアウトする (アプリだけ接続)。開いているアプリはすべて閉じる。
    /// 切断だけだと、アプリは接続先で開いたまま残る (次の接続で戻ってくる)。
    /// </summary>
    public void SignOut()
    {
        if (!IsAppOnly || !IsConnected || _closed)
        {
            return;
        }

        if (!HowdyRdp.App.Forms.Ui.Confirm(FindForm(),
                $"{Host.Title} でサインアウトしますか?\n\n" +
                "接続先の PC で、このユーザーがサインアウトします。この接続で開いたアプリだけでなく、" +
                "そのユーザーが接続先で開いているアプリはすべて閉じます。保存していない内容は消えることがあります。\n\n" +
                "アプリを残したまま終わるときは、ここで「キャンセル」を押してから、「切断」を押してください。",
                MessageBoxIcon.Warning))
        {
            return;
        }

        OpenApp(RemoteAppPresets.SignOut);
    }

    /// <summary>接続先。再接続のときは、編集後のホストに入れ替わる。</summary>
    public HostEntry Host { get; private set; }

    /// <summary>接続設定 (画面・ローカル リソース・エクスペリエンス)。</summary>
    public RdpOptions Options { get; private set; }

    /// <summary>リモートの画面の大きさ。ウィンドウがこれより小さいときは縮小して表示する。</summary>
    public Size DesktopSize => new(Options.DesktopWidth, Options.DesktopHeight);

    public bool IsConnected { get; private set; }

    /// <summary>今の接続の ID (接続ログで同じ接続の行を結ぶ)。Connect のたびに新しくなる。</summary>
    public Guid ConnectionId { get; private set; }

    /// <summary>ログオンした時刻。まだなら null。</summary>
    public DateTimeOffset? LoggedInAt { get; private set; }

    /// <summary>最後の切断の理由コード。</summary>
    public int LastDisconnectReason { get; private set; }

    /// <summary>最後の切断の拡張理由コード (RDP コントロールの ExtendedDisconnectReason)。分からなければ 0。</summary>
    public int LastExtendedReason { get; private set; }

    /// <summary>最後の切断がログオンの失敗なら、その種類。</summary>
    public RdpLogonFailure LastLogonFailure { get; private set; }

    /// <summary>接続を始めてから、まだ切断も閉じもしていない。</summary>
    public bool IsActive { get; private set; }

    /// <summary>接続を始めた (ConnectionId が決まったところ)。</summary>
    public event EventHandler? Connecting;

    /// <summary>タブやウィンドウを閉じてセッションを終えた (接続中または接続しかけだったとき)。</summary>
    public event EventHandler? Closed;

    /// <summary>接続先に届いた (通信がつながった。ログオンはまだ)。</summary>
    public event EventHandler? Reached;

    /// <summary>接続先の確認の警告 (証明書を確かめられない など) が出た。</summary>
    public event EventHandler? ServerWarningShown;

    /// <summary>接続先の確認の警告が閉じられた。</summary>
    public event EventHandler? ServerWarningClosed;

    /// <summary>ログオンまで終わった。</summary>
    public event EventHandler? LoggedIn;

    /// <summary>切断された。引数は画面に出す理由。</summary>
    public event EventHandler<string>? Disconnected;

    /// <summary>切断後に「再接続」が押された。パスワードは取り出し直す。</summary>
    public event EventHandler? ReconnectRequested;

    /// <summary>ログオンに失敗したあと「ホストの設定を編集」が押された。</summary>
    public event EventHandler? EditHostRequested;

    /// <summary>失敗の画面から開いたホストの設定が保存された。接続はせず、再接続を待つ。</summary>
    public void ShowHostEdited()
    {
        if (IsActive || _closed || IsDisposed)
        {
            return;
        }

        ShowOverlay("ホストの設定を保存しました。\n「再接続」で、新しい設定とパスワードで接続します。", showReconnect: true);
    }

    /// <summary>切断後の画面で「閉じる」が押された (タブを閉じる)。</summary>
    public event EventHandler? CloseRequested;

    public void Connect(HostEntry host, string password, RdpOptions options)
    {
        if (_closed)
        {
            return;
        }

        Host = host;
        Options = options;
        ConnectionId = Guid.NewGuid();
        LoggedInAt = null;
        LastLogonFailure = RdpLogonFailure.None;
        LastExtendedReason = 0;
        IsActive = true;
        _reached = false;
        _openedApps.Clear();
        _launching.Clear();
        Connecting?.Invoke(this, EventArgs.Empty);
        HideOverlay();
        _appPanel?.SetCanSignOut(false);
        _appPanel?.SetMessage(null, error: false);
        _appPanel?.SetWindowCount(null);
        ShowAppPanel("接続しています…");
#if NO_RDP_COM
        ShowOverlay("このビルドには RDP コントロールが入っていません (Windows 以外でビルドしたため)。", showReconnect: false);
#else
        DisposeRdp();

        try
        {
            StartRdp(password);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            DisposeRdp();
            var message = $"RDP コントロールを準備できませんでした。\n{ex.Message}";
            ShowOverlay(message, showReconnect: true);
            LastDisconnectReason = -1;
            IsActive = false;
            ClearPendingApps();
            Disconnected?.Invoke(this, message);
        }
#endif
    }

    /// <summary>
    /// セッションを閉じる。タブやウィンドウを破棄する前に必ず呼ぶ。
    /// 親を Dispose すると、WinForms は中の ActiveX を子のコントロールより先に解放する。
    /// そのあとで RDP コントロールに触ると COM の例外になるので、先に自分で切断して片づける。
    /// </summary>
    public void Shutdown()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        IsConnected = false;
        if (IsActive)
        {
            IsActive = false;
            Closed?.Invoke(this, EventArgs.Empty);
        }

#if !NO_RDP_COM
        // アプリだけ接続で、アプリの窓が前にあるまま片づけると、RDP コントロールが戻ってこずに固まる
        // (アプリの窓は別のスレッドにあり、消えるときに前に出す窓へ知らせて返事を待つため)。
        // 先に自分のウィンドウを前に出しておく
        if (Diag.Contains("activate") && IsAppOnly && _rdp is not null && FindForm() is { IsDisposed: false, Visible: true } form)
        {
            form.Activate();
        }

        DisposeRdp();
#endif
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // ボタンは説明の下に横に並べる (出ているものだけ)
        var top = (Height / 2) + 70;
        var buttons = new[] { _editButton, _reconnectButton, _closeButton }.Where(b => b.Visible).ToList();
        var left = (Width - (buttons.Sum(b => b.Width) + (12 * Math.Max(0, buttons.Count - 1)))) / 2;
        foreach (var button in buttons)
        {
            button.Location = new Point(left, top);
            left += button.Width + 12;
        }

        // 大きさを変えている途中は送らず、止まってから送る。
        // アプリだけ接続は、リモートの大きさを手元の画面全体に合わせてあるので、窓の大きさでは変えない
        if (IsConnected && !IsAppOnly)
        {
            _resizeTimer.Interval = 400;
            _resizeTimer.Stop();
            _resizeTimer.Start();
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        if (IsConnected && !IsAppOnly)
        {
            _resizeTimer.Stop();
            _resizeTimer.Start();
        }
    }

    /// <summary>
    /// リモートの画面の大きさ。ウィンドウの中の大きさそのまま (縮小や拡大はしない)。
    /// 幅は偶数、200 から 8192 の間 (RDP の決まり)。
    /// </summary>
    private static Size RemoteSizeFor(Size client)
    {
        var width = Math.Clamp(client.Width, 200, 8192) & ~1;
        var height = Math.Clamp(client.Height, 200, 8192);
        return new Size(width, height);
    }

    /// <summary>
    /// このコンピューターの表示スケール (125% など) を、リモートの拡大率にそのまま渡す。
    /// DeviceScaleFactor は 100 / 140 / 180 のどれかにする決まり。
    /// </summary>
    private (uint Desktop, uint Device) ScaleFactors()
    {
        var desktop = (uint)Math.Clamp((int)Math.Round(DeviceDpi * 100 / 96.0), 100, 500);
        var device = desktop switch
        {
            < 125 => 100u,
            < 175 => 140u,
            _ => 180u,
        };
        return (desktop, device);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _resizeTimer.Dispose();
            Shutdown();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// キーの組み合わせをリモートへ送る (Ctrl+Alt+Del など)。値はキーボードのスキャンコード。
    /// RDP コントロールの SendKeys を使う。拡張キー (Windows キーなど) は送れない。
    /// Delete は拡張なしの 0x53 (テンキーの Del) で送る。Windows はこれでも Ctrl+Alt+Del として受け取る。
    /// コントロールにフォーカスがないと、送ったキーがフォーカスが戻るまで止まったり落ちたりするので、
    /// 先にフォーカスを移し、移ったのを確かめてから送る。
    /// </summary>
    public async Task<bool> SendKeysAsync(params int[] scanCodes)
    {
#if NO_RDP_COM
        await Task.CompletedTask;
        return false;
#else
        var rdp = _rdp;
        if (rdp is null || !IsConnected || scanCodes.Length == 0)
        {
            return false;
        }

        // 押す順に押して、逆の順に離す
        var codes = scanCodes.Concat(scanCodes.Reverse()).ToArray();
        var keyUp = codes.Select((_, i) => i >= scanCodes.Length ? (short)-1 : (short)0).ToArray(); // VARIANT_BOOL

        try
        {
            // メニューが閉じてフォーカスが戻りきるのを待つ (最大 0.5 秒)
            for (var i = 0; i < 10 && !rdp.ContainsFocus; i++)
            {
                rdp.Focus();
                await Task.Delay(50);
                if (_rdp != rdp || !IsConnected)
                {
                    return false;
                }
            }

            return RdpKeys.Send(rdp.GetOcx(), codes, keyUp);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            return false;
        }
#endif
    }

    /// <summary>RDP コントロールが壊れている・解放済みのときに出る例外か。</summary>
    internal static bool IsComFailure(Exception ex) =>
        ex is System.Runtime.InteropServices.COMException
            or System.Runtime.InteropServices.InvalidComObjectException
            or AxHost.InvalidActiveXStateException
            or InvalidCastException
            or InvalidOperationException
            or ObjectDisposedException
            or ArgumentException;

#if !NO_RDP_COM
    private void StartRdp(string password)
    {
        _windowsBefore = RdpWarningFocus.Snapshot();
        var rdp = new AxMsRdpClient9NotSafeForScripting { Dock = DockStyle.Fill };
        Controls.Add(rdp);
        rdp.BringToFront();
        rdp.CreateControl();
        _rdp = rdp;

        // 古いコントロールや閉じたあとのイベントは無視する
        rdp.OnLoginComplete += (_, _) =>
        {
            if (_closed || !ReferenceEquals(rdp, _rdp))
            {
                return;
            }

            IsConnected = true;
            LoggedInAt = DateTimeOffset.Now;
            _appPanel?.SetCanSignOut(true);
            LoggedIn?.Invoke(this, EventArgs.Empty);

            // 接続中にウィンドウの大きさが変わっていたら合わせる
            _resizeTimer.Stop();
            _resizeTimer.Start();
        };
        rdp.OnConnected += (_, _) =>
        {
            if (!_closed && ReferenceEquals(rdp, _rdp))
            {
                _reached = true;
                Reached?.Invoke(this, EventArgs.Empty);

                // アプリだけ接続: 頼まれていたアプリをここで開く (つながる前には開けない)
                if (IsAppOnly)
                {
                    ShowAppPanel(null);
                    var pending = _pendingApps.ToList();
                    _pendingApps.Clear();
                    foreach (var app in pending)
                    {
                        StartProgram(rdp, app);
                    }
                }
            }
        };
        if (IsAppOnly)
        {
            rdp.OnRemoteProgramResult += (_, e) => OnProgramResult(rdp, e.bstrRemoteProgram, Convert.ToInt32(e.lError, System.Globalization.CultureInfo.InvariantCulture));
        }

        // 接続先の確認の警告 (証明書を確かめられない など)。「はい」を押すまで接続は進まない。
        // 警告がほかの窓の後ろに出ると、答えられないまま接続先が待ちきれずに切断する (理由コード 2308)。
        // 警告を前に出し、グレーの画面にも書いておく。「はい」「いいえ」はユーザーが選ぶ (こちらでは答えない)。
        rdp.OnAuthenticationWarningDisplayed += (_, _) =>
        {
            if (_closed || !ReferenceEquals(rdp, _rdp))
            {
                return;
            }

            ShowNotice("接続先の確認の画面 (「リモート デスクトップ接続」) が出ています。\n" +
                "内容を確かめて、つなぐなら「はい」を押してください。\n" +
                "見当たらないときは、タスクバーの「リモート デスクトップ接続」を選んでください。\n" +
                "しばらく答えないと、接続先が待ちきれずに切断します。");
            StopWarningFocus();
            _warningFocus = RdpWarningFocus.Start(_windowsBefore);
            ServerWarningShown?.Invoke(this, EventArgs.Empty);
        };
        rdp.OnAuthenticationWarningDismissed += (_, _) =>
        {
            StopWarningFocus();
            if (_closed || !ReferenceEquals(rdp, _rdp))
            {
                return;
            }

            HideNotice();
            ServerWarningClosed?.Invoke(this, EventArgs.Empty);
        };
        rdp.OnDisconnected += (_, e) => OnRdpDisconnected(rdp, e.discReason);
        rdp.OnFatalError += (_, e) => OnRdpDisconnected(rdp, -1, $"RDP コントロールで致命的なエラーが起きました (コード {e.errorCode})。");

        rdp.Server = Host.HostName;
        var (domain, user) = Host.SplitUserName();
        rdp.UserName = user;
        if (!string.IsNullOrEmpty(domain))
        {
            rdp.Domain = domain;
        }

        var o = Options;

        // 画面
        // 最初の解像度は、いまのウィンドウの中の大きさ (ウィンドウは設定の解像度に合わせて開いている)。
        // 縮小して表示するとにじむので、リモート側をウィンドウに合わせる。
        // アプリだけ接続は、アプリの窓を手元のどの画面にも置けるよう、手元の画面全体 (全モニター) の大きさにする。
        var remote = IsAppOnly ? RemoteSizeFor(SystemInformation.VirtualScreen.Size)
            : ClientSize.Width >= 200 && ClientSize.Height >= 200
            ? RemoteSizeFor(ClientSize)
            : new Size(o.DesktopWidth, o.DesktopHeight);
        rdp.DesktopWidth = remote.Width;
        rdp.DesktopHeight = remote.Height;
        _lastRemote = (remote, DeviceDpi);
        rdp.ColorDepth = o.ColorDepth;

        var advanced = rdp.AdvancedSettings9;
        advanced.RDPPort = Host.Port;
        advanced.EnableCredSspSupport = true; // NLA
        advanced.AuthenticationLevel = 2;     // サーバーの認証に失敗したら警告を出す (mstsc の既定と同じ)
        advanced.SmartSizing = false;         // 縮小するとにじんで重くなるので、しない (解像度をウィンドウに合わせる)

        // ローカル リソース
        advanced.RedirectClipboard = o.RedirectClipboard;
        advanced.RedirectPrinters = o.RedirectPrinters;
        advanced.RedirectDrives = o.RedirectDrives;
        advanced.RedirectSmartCards = o.RedirectSmartCards;
        advanced.AudioCaptureRedirectionMode = o.AudioCapture;
        var secured = rdp.SecuredSettings2;
        secured.AudioRedirectionMode = (int)o.AudioMode;
        secured.KeyboardHookMode = (int)o.KeyboardMode;

        // エクスペリエンス
        advanced.NetworkConnectionType = (uint)o.ConnectionType;
        advanced.BandwidthDetection = o.ConnectionType == RdpConnectionType.AutoDetect;
        advanced.BitmapPeristence = o.BitmapCache ? 1 : 0; // 名前のつづりは RDP コントロール側のまま
        advanced.EnableAutoReconnect = o.AutoReconnect;

        var ocx = rdp.GetOcx() ?? throw new InvalidOperationException("RDP コントロールを作れませんでした。");

        // 資格情報の保存と、コントロール自身のパスワード入力画面を出さない
        var nonScriptable4 = (IMsRdpClientNonScriptable4)ocx;
        nonScriptable4.AllowCredentialSaving = false;
        nonScriptable4.PromptForCredentials = false;

        // パスワードが違ったときに Windows の「お使いの資格情報は機能しませんでした」を出さない。
        // 出すと、Hello を通らずにパスワードを入れられ、「このアカウントを記憶する」で資格情報マネージャーに入ってしまう。
        // 出さなければ接続は失敗で終わり、howdy-rdp の画面から入れ直す。
        try
        {
            ((IMsRdpClientNonScriptable5)ocx).AllowPromptingForCredentials = false;
        }
        catch (Exception ex) when (ex is InvalidCastException || IsComFailure(ex))
        {
            // 古い RDP コントロール。上の PromptForCredentials だけで接続する
        }

        // このコンピューターの表示スケールをリモートにも使う (mstsc と同じ)
        try
        {
            var (desktopScale, deviceScale) = ScaleFactors();
            var extended = (IMsRdpExtendedSettings)ocx;
            object desktopValue = desktopScale;
            object deviceValue = deviceScale;
            extended.set_Property("DesktopScaleFactor", ref desktopValue);
            extended.set_Property("DeviceScaleFactor", ref deviceValue);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            // 古い RDP コントロールでは使えない。100% のまま接続する
        }

        // アプリだけ接続。つなぐ前に決める (つないでからは変えられない)。アプリはつながってから ServerStartProgram で開く
        if (IsAppOnly)
        {
            rdp.RemoteProgram.RemoteProgramMode = true;
            _appPanel?.BringToFront();
        }

        // パスワードはここでコントロールに渡すだけ
        ((IMsTscNonScriptable)ocx).ClearTextPassword = password;

        rdp.Connect();
    }

    /// <summary>接続先でアプリを開く。結果は OnRemoteProgramResult に届く。</summary>
    private void StartProgram(AxMsRdpClient9NotSafeForScripting rdp, RemoteAppEntry app)
    {
        try
        {
            _launching.Enqueue(app);
            rdp.RemoteProgram.ServerStartProgram(app.Path, string.Empty, "%HOMEDRIVE%%HOMEPATH%", true, app.Arguments, false);
            _appPanel?.SetMessage($"{app.Title} を開いています…", error: false);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            // 呼べなかったときは結果のイベントも来ないので、ここで失敗として扱う
            RemoveLaunching(app);
            ReportAppResult(app, RemoteAppResults.Failure, $"{RemoteAppResults.Describe(RemoteAppResults.Failure)}\n{ex.Message}");
        }
    }

    private void OnProgramResult(AxMsRdpClient9NotSafeForScripting rdp, string? program, int code)
    {
        if (_closed || !ReferenceEquals(rdp, _rdp) || IsDisposed)
        {
            return;
        }

        // どのアプリの結果か。届いたパスで探し、なければ呼んだ順の先頭
        var app = _launching.FirstOrDefault(a => string.Equals(a.Path, program, StringComparison.OrdinalIgnoreCase))
            ?? (_launching.Count > 0 ? _launching.Peek() : new RemoteAppEntry { Path = program ?? "" });
        RemoveLaunching(app);
        ReportAppResult(app, code, RemoteAppResults.Describe(code));
    }

    private void RemoveLaunching(RemoteAppEntry app)
    {
        var rest = _launching.Where(a => !ReferenceEquals(a, app)).ToList();
        _launching.Clear();
        foreach (var a in rest)
        {
            _launching.Enqueue(a);
        }
    }

    /// <summary>
    /// ウィンドウの大きさに合わせて、リモートの解像度を変える (mstsc の動的な解像度と同じ)。
    /// 接続先が Windows 8.1 / Server 2012 R2 より古いと変えられないので、そのときは元の大きさのまま
    /// (縮小せず、はみ出した分はスクロール バーで見る)。
    /// </summary>
    private void UpdateRemoteSize()
    {
        // アプリだけ接続は、手元の画面全体の大きさのまま (タブの小さな画面に合わせない)
        if (IsAppOnly)
        {
            return;
        }

        var rdp = _rdp;
        if (rdp is null || !IsConnected || _closed || ClientSize.Width < 50 || ClientSize.Height < 50)
        {
            return;
        }

        var size = RemoteSizeFor(ClientSize);
        if (_lastRemote == (size, DeviceDpi))
        {
            return;
        }

        var (desktopScale, deviceScale) = ScaleFactors();

        // 物理的な大きさはミリメートル
        var widthMm = (uint)Math.Round(size.Width * 25.4 / DeviceDpi);
        var heightMm = (uint)Math.Round(size.Height * 25.4 / DeviceDpi);
        try
        {
            rdp.UpdateSessionDisplaySettings((uint)size.Width, (uint)size.Height, widthMm, heightMm, 0, desktopScale, deviceScale);
            _lastRemote = (size, DeviceDpi);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            // 接続の直後はまだ変えられないことがあるので、少し待ってもう一度。
            // 接続先が対応していないときは、そのまま (元の大きさ) にする。
            if (LoggedInAt is { } at && DateTimeOffset.Now - at < TimeSpan.FromSeconds(15))
            {
                _resizeTimer.Interval = 1000;
                _resizeTimer.Start();
            }
        }
    }

    private void OnRdpDisconnected(AxMsRdpClient9NotSafeForScripting rdp, int reason, string? message = null)
    {
        // 自分で閉じた・作り直したあとのイベントは扱わない (解放済みのコントロールに触らない)
        if (_closed || !ReferenceEquals(rdp, _rdp) || IsDisposed)
        {
            return;
        }

        StopWarningFocus();
        var wasConnected = IsConnected;
        IsConnected = false;
        LastDisconnectReason = reason;
        try
        {
            LastExtendedReason = (int)rdp.ExtendedDisconnectReason;
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
            LastExtendedReason = 0;
        }

        LastLogonFailure = wasConnected ? RdpLogonFailure.None : RdpLogonFailures.Classify(reason);
        if (message is null && LastLogonFailure != RdpLogonFailure.None)
        {
            message = RdpLogonFailures.Describe(LastLogonFailure, reason);
        }

        message ??= DescribeDisconnect(rdp, reason, wasConnected);

        if (!IsHandleCreated)
        {
            return;
        }

        BeginInvoke(() =>
        {
            if (_closed || IsDisposed || !ReferenceEquals(rdp, _rdp))
            {
                return;
            }

            DisposeRdp();
            IsActive = false;
            ClearPendingApps();
            ShowOverlay(message, showReconnect: true, showEdit: LastLogonFailure is RdpLogonFailure.WrongCredentials or RdpLogonFailure.PasswordExpired);
            Disconnected?.Invoke(this, message);
        });
    }

    private static string DescribeDisconnect(AxMsRdpClient9NotSafeForScripting rdp, int reason, bool wasConnected)
    {
        // 1: こちらから切断、2: 接続先でログオフや切断、3: 接続先から切断
        if (reason is 1 or 2 or 3 && wasConnected)
        {
            return "切断しました。";
        }

        string? detail = null;
        try
        {
            detail = rdp.GetErrorDescription((uint)reason, (uint)rdp.ExtendedDisconnectReason);
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
        }

        return string.IsNullOrWhiteSpace(detail)
            ? $"接続できませんでした (理由コード {reason})。"
            : $"接続できませんでした。\n{detail}";
    }

    /// <summary>
    /// RDP コントロールを切断して破棄する。先に _rdp を外すので、このあと届くイベントは無視される。
    /// すでに解放されていても例外は外に出さない。
    /// </summary>
    private static readonly string Diag = Environment.GetEnvironmentVariable("HOWDY_DIAG") ?? "";
    internal static string DiagLog = "";

    private void DisposeRdp()
    {
        StopWarningFocus();
        if (_rdp is null)
        {
            return;
        }

        var rdp = _rdp;
        _rdp = null;

        if (!rdp.IsDisposed)
        {
            try
            {
                if (rdp.Connected != 0)
                {
                    rdp.Disconnect();
                    var t0 = Environment.TickCount64;
                    while (rdp.Connected != 0 && Environment.TickCount64 - t0 < 3000 && (Diag.Contains("pump") || Diag.Contains("join")))
                    {
                        if (Diag.Contains("pump")) { Application.DoEvents(); Thread.Sleep(10); } else { Thread.CurrentThread.Join(20); }
                    }

                    DiagLog = $"待った {Environment.TickCount64 - t0} ms、Connected {rdp.Connected}、アプリの窓 {RemoteAppWindows.Find().Count}";
                }
            }
            catch (Exception ex) when (IsComFailure(ex))
            {
            }
        }

        try
        {
            Controls.Remove(rdp);
            rdp.Dispose();
        }
        catch (Exception ex) when (IsComFailure(ex))
        {
        }
    }
#endif

#if !NO_RDP_COM
    private void StopWarningFocus()
    {
        _warningFocus?.Dispose();
        _warningFocus = null;
    }
#endif

    /// <summary>アプリを開いた結果を、画面とイベントに出す。</summary>
    private void ReportAppResult(RemoteAppEntry app, int code, string? reason)
    {
        if (_closed || IsDisposed)
        {
            return;
        }

        var signOut = RemoteAppPresets.IsSignOut(app);
        var resume = RemoteAppPresets.IsResume(app);
        if (code == RemoteAppResults.Ok)
        {
            if (!signOut && !resume)
            {
                _openedApps.Add(app.Title);
            }

            _appPanel?.SetOpened(_openedApps);

            // 戻す結果が、あとから開いたアプリの知らせを上書きしないように
            if (!resume || _openedApps.Count == 0)
            {
                _appPanel?.SetMessage(
                    signOut ? "サインアウトしています…"
                    : resume ? "接続先で開いたままのアプリがあれば、手元のデスクトップに窓が戻ります。"
                    : $"{app.Title} を開きました。手元のデスクトップに窓が出ます。",
                    error: false);
            }
        }
        else if (resume)
        {
            _appPanel?.SetMessage($"開いたままのアプリの窓を戻せませんでした。{reason}", error: true);
        }
        else
        {
            _appPanel?.SetMessage($"{app.Title}: {reason}", error: true);
        }

        AppResult?.Invoke(this, new RemoteAppResultEventArgs(app, code, reason));
    }

    /// <summary>つながらずに終わったので、開くのを待っていたアプリを捨てる (接続の失敗はログに残っている)。</summary>
    private void ClearPendingApps()
    {
        _pendingApps.Clear();
        _launching.Clear();
    }

    /// <summary>手元に出ているアプリの窓の数を画面に出す (分からないときは null)。</summary>
    public void ShowAppWindowCount(int? count) => _appPanel?.SetWindowCount(count);

    /// <summary>アプリだけ接続の画面を前に出す。message が null なら「接続中」の説明。</summary>
    private void ShowAppPanel(string? message)
    {
        if (_appPanel is null || IsDisposed)
        {
            return;
        }

        _appPanel.SetStatus(message ?? "接続中です。アプリは手元のデスクトップに、別の窓で出ます。\n" +
            "「切断」かタブを閉じると切断します。切断してもアプリは接続先で開いたまま残り、次に接続したときに戻ってきます。" +
            "アプリも全部閉じて終わるときは、「アプリを開く」のメニューの「サインアウト」を使います。", connecting: message is not null);
        _appPanel.SetOpened(_openedApps);
        _appPanel.Visible = true;
        _appPanel.BringToFront();
    }

    /// <summary>接続中の画面 (グレーの画面) の上に、ボタンなしで説明だけを出す。</summary>
    private void ShowNotice(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        HideOverlay();
        _overlay.Text = message;
        _overlay.Visible = true;
        _overlay.BringToFront();
    }

    /// <summary>ShowNotice の説明を消す (ボタンつきの切断の画面は消さない)。</summary>
    private void HideNotice()
    {
        if (!IsDisposed && !_reconnectButton.Visible)
        {
            _overlay.Visible = false;
        }
    }

    private void ShowOverlay(string message, bool showReconnect, bool showEdit = false)
    {
        if (IsDisposed)
        {
            return;
        }

        _overlay.Text = message;
        _overlay.Visible = true;
        _overlay.BringToFront();
        if (_appPanel is not null)
        {
            _appPanel.Visible = false;
        }

        _reconnectButton.Visible = showReconnect;
        _reconnectButton.Text = showEdit ? "同じパスワードで再接続" : "再接続";
        _reconnectButton.BringToFront();
        _editButton.Visible = showEdit;
        _editButton.BringToFront();
        _closeButton.Visible = showReconnect;
        _closeButton.BringToFront();
        OnResize(EventArgs.Empty);
    }

    private void HideOverlay()
    {
        _overlay.Visible = false;
        _reconnectButton.Visible = false;
        _editButton.Visible = false;
        _closeButton.Visible = false;
    }
}
