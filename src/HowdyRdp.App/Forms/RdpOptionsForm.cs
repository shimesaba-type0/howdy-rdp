using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// RDP の接続設定。mstsc の「画面」「ローカル リソース」「エクスペリエンス」に当たるもの。
/// 設定画面 (全体の既定値) とホストの編集 (そのホストだけの設定) の両方から開く。
/// </summary>
internal sealed class RdpOptionsForm : Form
{
    private readonly ComboBox _resolution = Combo(220);
    private readonly ComboBox _colorDepth = Combo(220);
    private readonly ComboBox _audio = Combo(260);
    private readonly CheckBox _audioCapture = Check("このコンピューターのマイクをリモートで使う");
    private readonly ComboBox _keyboard = Combo(260);
    private readonly CheckBox _clipboard = Check("クリップボード");
    private readonly CheckBox _printers = Check("プリンター");
    private readonly CheckBox _drives = Check("このコンピューターのドライブ (すべて)");
    private readonly CheckBox _smartCards = Check("スマート カード");
    private readonly ComboBox _connection = Combo(380);
    private readonly CheckBox _bitmapCache = Check("ビットマップのキャッシュを保持する");
    private readonly CheckBox _autoReconnect = Check("接続が切れたら再接続する");

    public RdpOptionsForm(string title, RdpOptions initial)
    {
        Ui.SetupDialog(this, title);

        foreach (var (w, h) in RdpOptions.Resolutions)
        {
            _resolution.Items.Add(new Choice<(int, int)>((w, h), $"{w} × {h} ピクセル"));
        }

        _colorDepth.Items.Add(new Choice<int>(15, "High Color (15 ビット)"));
        _colorDepth.Items.Add(new Choice<int>(16, "High Color (16 ビット)"));
        _colorDepth.Items.Add(new Choice<int>(24, "True Color (24 ビット)"));
        _colorDepth.Items.Add(new Choice<int>(32, "最高品質 (32 ビット)"));

        _audio.Items.Add(new Choice<RdpAudioMode>(RdpAudioMode.ThisComputer, "このコンピューターで再生する"));
        _audio.Items.Add(new Choice<RdpAudioMode>(RdpAudioMode.RemoteComputer, "リモート コンピューターで再生する"));
        _audio.Items.Add(new Choice<RdpAudioMode>(RdpAudioMode.DoNotPlay, "再生しない"));

        _keyboard.Items.Add(new Choice<RdpKeyboardMode>(RdpKeyboardMode.ThisComputer, "このコンピューター"));
        _keyboard.Items.Add(new Choice<RdpKeyboardMode>(RdpKeyboardMode.RemoteComputer, "リモート コンピューター"));
        _keyboard.Items.Add(new Choice<RdpKeyboardMode>(RdpKeyboardMode.FullScreenOnly, "全画面表示の使用時のみ"));

        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.AutoDetect, "接続品質の自動検出"));
        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.Lan, "LAN (10 Mbps 以上)"));
        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.Wan, "WAN (10 Mbps 以上、待ち時間が長い)"));
        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.HighSpeedBroadband, "高速ブロードバンド (2 Mbps - 10 Mbps)"));
        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.Satellite, "衛星 (2 Mbps - 16 Mbps、待ち時間が長い)"));
        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.LowSpeedBroadband, "低速ブロードバンド (256 Kbps - 2 Mbps)"));
        _connection.Items.Add(new Choice<RdpConnectionType>(RdpConnectionType.Modem, "モデム (56 Kbps)"));

        LoadOptions(initial.Clone().Normalize());

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 4) };
        tabs.TabPages.Add(Page("画面",
            Ui.Caption("最初のウィンドウの大きさ"),
            _resolution,
            Ui.Note("セッションのウィンドウをこの大きさで開きます (画面に入らないときは入る大きさで)。ウィンドウの大きさを変えると、リモートの解像度もそれに合わせます (縮小はしないので、文字がにじみません)。howdy-rdp は全画面にしないので、「すべてのモニターを使用する」はありません。"),
            Ui.Caption("色の深度"),
            _colorDepth));
        tabs.TabPages.Add(Page("ローカル リソース",
            Ui.Caption("リモート オーディオ"),
            _audio,
            _audioCapture,
            Ui.Caption("Windows のキーの組み合わせ (Alt+Tab など) の送り先"),
            _keyboard,
            Ui.Note("「全画面表示の使用時のみ」は、全画面にしない howdy-rdp では「このコンピューター」と同じです。Ctrl+Alt+Del はセッションのウィンドウの「キーを送る」から送れます。"),
            Ui.Caption("リモートで使うもの"),
            _clipboard,
            _printers,
            _drives,
            _smartCards));
        tabs.TabPages.Add(Page("エクスペリエンス",
            Ui.Caption("接続速度"),
            _connection,
            Ui.Note("速度に合わせて、壁紙やアニメーションなどの見た目を Windows が自動で調整します。"),
            _bitmapCache,
            _autoReconnect));

        AutoSize = false;
        ClientSize = new Size(500, 470);
        Controls.Add(tabs);
        Controls.Add(Ui.DialogButtons(this, "OK"));
    }

    /// <summary>OK を押したときの設定。</summary>
    public RdpOptions Options { get; private set; } = new();

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK)
        {
            Options = Read();
        }

        base.OnFormClosing(e);
    }

    private void LoadOptions(RdpOptions o)
    {
        SelectValue(_resolution, (o.DesktopWidth, o.DesktopHeight));
        SelectValue(_colorDepth, o.ColorDepth);
        SelectValue(_audio, o.AudioMode);
        _audioCapture.Checked = o.AudioCapture;
        SelectValue(_keyboard, o.KeyboardMode);
        _clipboard.Checked = o.RedirectClipboard;
        _printers.Checked = o.RedirectPrinters;
        _drives.Checked = o.RedirectDrives;
        _smartCards.Checked = o.RedirectSmartCards;
        SelectValue(_connection, o.ConnectionType);
        _bitmapCache.Checked = o.BitmapCache;
        _autoReconnect.Checked = o.AutoReconnect;
    }

    private RdpOptions Read()
    {
        var (w, h) = Selected<(int, int)>(_resolution);
        return new RdpOptions
        {
            DesktopWidth = w,
            DesktopHeight = h,
            ColorDepth = Selected<int>(_colorDepth),
            AudioMode = Selected<RdpAudioMode>(_audio),
            AudioCapture = _audioCapture.Checked,
            KeyboardMode = Selected<RdpKeyboardMode>(_keyboard),
            RedirectClipboard = _clipboard.Checked,
            RedirectPrinters = _printers.Checked,
            RedirectDrives = _drives.Checked,
            RedirectSmartCards = _smartCards.Checked,
            ConnectionType = Selected<RdpConnectionType>(_connection),
            BitmapCache = _bitmapCache.Checked,
            AutoReconnect = _autoReconnect.Checked,
        }.Normalize();
    }

    private static TabPage Page(string title, params Control[] controls)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        var stack = Ui.Stack();
        stack.AutoScroll = true;
        foreach (var control in controls)
        {
            stack.Controls.Add(control);
        }

        page.Controls.Add(stack);
        return page;
    }

    private static ComboBox Combo(int width) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 2) };

    private static void SelectValue<T>(ComboBox combo, T value)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is Choice<T> c && EqualityComparer<T>.Default.Equals(c.Value, value))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private static T Selected<T>(ComboBox combo) => ((Choice<T>)combo.SelectedItem!).Value;

    private sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }
}
