using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using AxMSTSCLib;
using MSTSCLib;

namespace RemoteAppProbe;

/// <summary>
/// 試作: RDP ActiveX (MsRdpClient9NotSafeForScripting) の RemoteApp モードで、
/// リモートのアプリの窓が出るか (黒い画面になるか) を確かめる。
/// 起きたこと (イベント・窓) はすべて下のログに出す。パスワードはログにも出さず、保存もしない。
/// </summary>
internal sealed class ProbeForm : Form
{
    private enum Mode
    {
        /// <summary>つないだあとで ServerStartProgram でアプリを開く (Microsoft の説明どおりの方法)。</summary>
        StartAfterConnect,

        /// <summary>つなぐ前にアプリを指定しておく (.rdp ファイルの remoteapplicationprogram と同じ)。</summary>
        PresetBeforeConnect,

        /// <summary>比べる用: ふつうのデスクトップ接続。</summary>
        Desktop,
    }

    private readonly TextBox _host = new() { Width = 260 };
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 3389, Width = 90 };
    private readonly TextBox _user = new() { Width = 260, PlaceholderText = "例: user または PC名\\user" };
    private readonly TextBox _password = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly ComboBox _app = new() { Width = 360, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly TextBox _args = new() { Width = 360, PlaceholderText = "なし (イベント ビューアーなら eventvwr.msc)" };
    private readonly RadioButton _modeStart = new() { Text = "アプリだけ: つないでから開く (おすすめ・最初はこれ)", AutoSize = true, Checked = true };
    private readonly RadioButton _modePreset = new() { Text = "アプリだけ: つなぐ前に指定する (.rdp と同じ方法)", AutoSize = true };
    private readonly RadioButton _modeDesktop = new() { Text = "デスクトップ全体 (比べる用。パスワードなどが合っているかの確認)", AutoSize = true };
    private readonly Button _connect = new() { Text = "接続", AutoSize = true };
    private readonly Button _openAgain = new() { Text = "このアプリをもう 1 つ開く", AutoSize = true, Enabled = false };
    private readonly Button _windows = new() { Text = "窓の一覧をログに出す", AutoSize = true };
    private readonly Button _disconnect = new() { Text = "切断", AutoSize = true, Enabled = false };
    private readonly Button _copy = new() { Text = "ログをコピー", AutoSize = true };
    private readonly TextBox _log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9f),
    };

    /// <summary>RDP コントロールを置く場所。アプリだけ接続のとき、ここに何が映るか (黒・青・何もなし) も見る。</summary>
    private readonly Panel _controlHost = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(240, 240, 240) };

    private AxMsRdpClient9NotSafeForScripting? _rdp;
    private Mode _mode;
    private bool _connected;

    public ProbeForm()
    {
        Text = "howdy-rdp 試作: アプリだけ接続 (RemoteApp) を試す";
        ClientSize = new Size(1100, 760);
        StartPosition = FormStartPosition.CenterScreen;

        _app.Items.AddRange(new object[]
        {
            @"C:\Windows\System32\charmap.exe",
            @"C:\Windows\System32\mmc.exe",
            "||howdy-charmap",
            "||howdy-eventvwr",
        });
        _app.SelectedIndex = 0;

        var form = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(form, "ホスト名か IP アドレス", _host);
        AddRow(form, "ポート", _port);
        AddRow(form, "ユーザー名", _user);
        AddRow(form, "パスワード (保存しません)", _password);
        var modes = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        modes.Controls.AddRange(new Control[] { _modeStart, _modePreset, _modeDesktop });
        AddRow(form, "つなぎ方", modes);
        AddRow(form, "アプリ (パスか ||別名)", _app);
        AddRow(form, "引数", _args);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        buttons.Controls.AddRange(new Control[] { _connect, _openAgain, _windows, _disconnect, _copy });
        AddRow(form, string.Empty, buttons);

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 640 };
        var logBox = new GroupBox { Text = "ログ (起きたことを順に)", Dock = DockStyle.Fill };
        logBox.Controls.Add(_log);
        var controlBox = new GroupBox { Text = "RDP コントロールの中身 (アプリだけ接続のとき、ここがどう見えるか)", Dock = DockStyle.Fill };
        controlBox.Controls.Add(_controlHost);
        split.Panel1.Controls.Add(logBox);
        split.Panel2.Controls.Add(controlBox);

        Controls.Add(split);
        Controls.Add(form);

        _connect.Click += (_, _) => Connect();
        _openAgain.Click += (_, _) => StartProgram();
        _windows.Click += (_, _) => LogWindows();
        _disconnect.Click += (_, _) => Disconnect();
        _copy.Click += (_, _) =>
        {
            if (_log.TextLength > 0)
            {
                Clipboard.SetText(_log.Text);
            }
        };

        Log($"試作を起動しました。Windows {Environment.OSVersion.Version} / .NET {Environment.Version} / 64bit={Environment.Is64BitProcess}");
        Log($"mstscax.dll の版: {MstscaxVersion()}");
        Log($"画面全体の大きさ: {SystemInformation.VirtualScreen} / DPI {DeviceDpi}");
    }

    private static void AddRow(TableLayoutPanel table, string label, Control control)
    {
        var row = table.RowCount++;
        table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 12, 3) }, 0, row);
        table.Controls.Add(control, 1, row);
    }

    private Mode SelectedMode => _modeStart.Checked ? Mode.StartAfterConnect : _modePreset.Checked ? Mode.PresetBeforeConnect : Mode.Desktop;

    private void Connect()
    {
        if (string.IsNullOrWhiteSpace(_host.Text) || string.IsNullOrWhiteSpace(_user.Text))
        {
            Log("ホスト名とユーザー名を入れてください。");
            return;
        }

        DisposeRdp();
        _mode = SelectedMode;
        Log($"---- 接続します: {_host.Text.Trim()}:{_port.Value} / つなぎ方 = {ModeText(_mode)} / アプリ = {_app.Text} / 引数 = {Show(_args.Text)}");

        try
        {
            var rdp = new AxMsRdpClient9NotSafeForScripting { Dock = DockStyle.Fill };
            _controlHost.Controls.Add(rdp);
            rdp.CreateControl();
            _rdp = rdp;
            Hook(rdp);

            rdp.Server = _host.Text.Trim();
            var user = _user.Text.Trim();
            var slash = user.IndexOf('\\');
            if (slash > 0)
            {
                rdp.Domain = user[..slash];
                rdp.UserName = user[(slash + 1)..];
            }
            else
            {
                rdp.UserName = user;
            }

            // アプリだけ接続では、リモートの画面をこちらの画面全体と同じ大きさにする (mstsc と同じ)。
            // リモートの窓は、この大きさの見えないデスクトップの上の位置で、こちらの画面に出る。
            var size = _mode == Mode.Desktop
                ? new Size(1280, 800)
                : new Size(Math.Clamp(SystemInformation.VirtualScreen.Width, 200, 8192) & ~1, Math.Clamp(SystemInformation.VirtualScreen.Height, 200, 8192));
            rdp.DesktopWidth = size.Width;
            rdp.DesktopHeight = size.Height;
            rdp.ColorDepth = 32;
            Log($"リモートの画面の大きさ: {size.Width} x {size.Height}");

            var advanced = rdp.AdvancedSettings9;
            advanced.RDPPort = (int)_port.Value;
            advanced.EnableCredSspSupport = true; // NLA (howdy-rdp と同じ)
            advanced.AuthenticationLevel = 2;     // 接続先を確かめられないときは警告 (howdy-rdp と同じ)
            advanced.RedirectClipboard = true;

            var ocx = rdp.GetOcx() ?? throw new InvalidOperationException("RDP コントロールを作れませんでした。");
            var nonScriptable4 = (IMsRdpClientNonScriptable4)ocx;
            nonScriptable4.AllowCredentialSaving = false;
            nonScriptable4.PromptForCredentials = false;
            try
            {
                ((IMsRdpClientNonScriptable5)ocx).AllowPromptingForCredentials = false;
            }
            catch (Exception ex)
            {
                Log($"(AllowPromptingForCredentials は使えませんでした: {ex.GetType().Name})");
            }

            if (_mode != Mode.Desktop)
            {
                var remote = rdp.RemoteProgram;
                remote.RemoteProgramMode = true;
                Log("RemoteProgramMode = true にしました。");

                if (_mode == Mode.PresetBeforeConnect)
                {
                    var remote2 = (ITSRemoteProgram2)remote;
                    remote2.RemoteApplicationName = "howdy-rdp probe";
                    remote2.RemoteApplicationProgram = _app.Text.Trim();
                    remote2.RemoteApplicationArgs = _args.Text.Trim();
                    Log("つなぐ前にアプリを指定しました (RemoteApplicationProgram / RemoteApplicationArgs)。");
                }
            }

            // パスワードはここでコントロールに渡すだけ (保存もログもしない)
            ((IMsTscNonScriptable)ocx).ClearTextPassword = _password.Text;

            rdp.Connect();
            Log("Connect() を呼びました。");
            _connect.Enabled = false;
            _disconnect.Enabled = true;
        }
        catch (Exception ex)
        {
            Log($"接続の準備で失敗: {Describe(ex)}");
            DisposeRdp();
        }
    }

    private void Hook(AxMsRdpClient9NotSafeForScripting rdp)
    {
        rdp.OnConnecting += (_, _) => Log("[イベント] OnConnecting (つなぎ始めた)");
        rdp.OnConnected += (_, _) =>
        {
            Log("[イベント] OnConnected (接続先に届いた)");
            _connected = true;
            if (_mode == Mode.StartAfterConnect)
            {
                StartProgram();
            }

            _openAgain.Enabled = _mode != Mode.Desktop;
        };
        rdp.OnLoginComplete += (_, _) => Log("[イベント] OnLoginComplete (サインインが済んだ)");
        rdp.OnLogonError += (_, e) => Log($"[イベント] OnLogonError {Fields(e)}");
        rdp.OnWarning += (_, e) => Log($"[イベント] OnWarning {Fields(e)}");
        rdp.OnFatalError += (_, e) => Log($"[イベント] OnFatalError {Fields(e)}");
        rdp.OnAuthenticationWarningDisplayed += (_, _) => Log("[イベント] 接続先の確認の画面が出た (内容を見て「はい」で進む)");
        rdp.OnAuthenticationWarningDismissed += (_, _) => Log("[イベント] 接続先の確認の画面が閉じた");
        rdp.OnRemoteProgramResult += (_, e) => Log($"[イベント] OnRemoteProgramResult {Fields(e)} → {ProgramResultText(e)}");
        rdp.OnRemoteProgramDisplayed += (_, e) => Log($"[イベント] OnRemoteProgramDisplayed {Fields(e)}");
        rdp.OnRemoteWindowDisplayed += (_, e) =>
        {
            Log($"[イベント] OnRemoteWindowDisplayed {Fields(e)}");
            LogWindows();
        };
        rdp.OnDisconnected += (_, e) =>
        {
            var reason = e.discReason;
            var extended = "?";
            var text = "?";
            try
            {
                var ext = rdp.ExtendedDisconnectReason;
                extended = ((int)ext).ToString();
                text = rdp.GetErrorDescription((uint)reason, (uint)ext);
            }
            catch (Exception ex)
            {
                text = $"(説明を取れませんでした: {ex.GetType().Name})";
            }

            Log($"[イベント] OnDisconnected 理由コード {reason} / 拡張コード {extended} / {text}");
            _connected = false;
            _connect.Enabled = true;
            _openAgain.Enabled = false;
            _disconnect.Enabled = false;
        };
    }

    /// <summary>つないだあとでアプリを開く (ServerStartProgram)。結果は OnRemoteProgramResult に来る。</summary>
    private void StartProgram()
    {
        var rdp = _rdp;
        if (rdp is null || !_connected)
        {
            Log("まだつながっていません。");
            return;
        }

        var app = _app.Text.Trim();
        var args = _args.Text.Trim();
        try
        {
            rdp.RemoteProgram.ServerStartProgram(app, string.Empty, "%HOMEDRIVE%%HOMEPATH%", true, args, false);
            Log($"ServerStartProgram を呼びました: {app} {args}");
        }
        catch (Exception ex)
        {
            Log($"ServerStartProgram で失敗: {Describe(ex)}");
        }
    }

    private void Disconnect()
    {
        try
        {
            if (_rdp is { } rdp && rdp.Connected != 0)
            {
                rdp.Disconnect();
                Log("Disconnect() を呼びました。");
            }
        }
        catch (Exception ex)
        {
            Log($"切断で失敗: {Describe(ex)}");
        }
    }

    private void DisposeRdp()
    {
        var rdp = _rdp;
        _rdp = null;
        _connected = false;
        _connect.Enabled = true;
        _openAgain.Enabled = false;
        _disconnect.Enabled = false;
        if (rdp is null)
        {
            return;
        }

        try
        {
            if (rdp.Connected != 0)
            {
                rdp.Disconnect();
            }
        }
        catch (Exception)
        {
            // 片づけの途中。無視する
        }

        _controlHost.Controls.Remove(rdp);
        try
        {
            rdp.Dispose();
        }
        catch (Exception)
        {
            // 片づけの途中。無視する
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        DisposeRdp();
        base.OnFormClosing(e);
    }

    // ---- ログ ----

    private void Log(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}";
        if (InvokeRequired)
        {
            BeginInvoke(() => _log.AppendText(line));
        }
        else
        {
            _log.AppendText(line);
        }
    }

    private static string ModeText(Mode mode) => mode switch
    {
        Mode.StartAfterConnect => "アプリだけ (つないでから開く)",
        Mode.PresetBeforeConnect => "アプリだけ (つなぐ前に指定)",
        _ => "デスクトップ全体",
    };

    private static string Show(string text) => string.IsNullOrWhiteSpace(text) ? "(なし)" : text.Trim();

    /// <summary>イベントの中身 (公開フィールド) を「名前=値」で並べる。ウィンドウ ハンドルなら、その窓の様子も添える。</summary>
    private static string Fields(object e)
    {
        var parts = new List<string>();
        foreach (var field in e.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = field.GetValue(e);
            var text = $"{field.Name}={value}";
            if (field.Name.Contains("hwnd", StringComparison.OrdinalIgnoreCase) && ToHandle(value) is { } hwnd && hwnd != IntPtr.Zero)
            {
                text += $" ({WindowText(hwnd)})";
            }

            parts.Add(text);
        }

        return parts.Count == 0 ? "(中身なし)" : string.Join(", ", parts);
    }

    private static IntPtr? ToHandle(object? value) => value switch
    {
        IntPtr p => p,
        int i => new IntPtr(i),
        uint u => new IntPtr(unchecked((int)u)),
        long l => new IntPtr(l),
        _ => null,
    };

    /// <summary>OnRemoteProgramResult の lError の意味 (Microsoft の RemoteProgramResult の説明より)。</summary>
    private static string ProgramResultText(object e)
    {
        var field = e.GetType().GetField("lError") ?? e.GetType().GetFields().FirstOrDefault(f => f.FieldType == typeof(int));
        if (field?.GetValue(e) is not int code)
        {
            return "(結果のコードを読めませんでした)";
        }

        return code switch
        {
            0 => "0: 開けた",
            1 => "1: 接続先がロック中",
            2 => "2: やりとりの誤り",
            3 => "3: 許可リストにない (.reg が効いていない・パスか引数が登録と違う)",
            4 => "4: ネットワーク上のパスは使えない",
            5 => "5: ファイルが見つからない",
            6 => "6: 失敗",
            7 => "7: フックが読み込まれていない",
            _ => $"{code}: (知らないコード)",
        };
    }

    private static string Describe(Exception ex) =>
        ex is COMException com ? $"{ex.GetType().Name} 0x{com.HResult:X8} {ex.Message}" : $"{ex.GetType().Name} {ex.Message}";

    private static string MstscaxVersion()
    {
        try
        {
            var path = Path.Combine(Environment.SystemDirectory, "mstscax.dll");
            return FileVersionInfo.GetVersionInfo(path).FileVersion ?? "?";
        }
        catch (Exception ex)
        {
            return $"? ({ex.GetType().Name})";
        }
    }

    // ---- 窓の一覧 (リモートのアプリの窓が、この試作のプロセスの窓として出ているか) ----

    private void LogWindows()
    {
        var pid = (uint)Environment.ProcessId;
        var lines = new List<string>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var owner);
            if (owner == pid && IsWindowVisible(hwnd) && hwnd != Handle)
            {
                lines.Add("    " + WindowText(hwnd));
            }

            return true;
        }, IntPtr.Zero);

        Log($"この試作が出している窓 (見えているもの、この画面を除く): {lines.Count} 個");
        foreach (var line in lines)
        {
            Log(line);
        }
    }

    private static string WindowText(IntPtr hwnd)
    {
        var title = new StringBuilder(256);
        GetWindowText(hwnd, title, title.Capacity);
        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        GetWindowRect(hwnd, out var r);
        return $"0x{hwnd.ToInt64():X} クラス「{cls}」 題「{title}」 位置 {r.Left},{r.Top} 大きさ {r.Right - r.Left}x{r.Bottom - r.Top} 見える={IsWindowVisible(hwnd)}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
}
