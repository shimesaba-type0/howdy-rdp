using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>全体の設定。タブで「全般」「接続」「見た目」「コマンド」「ログ」に分ける。</summary>
internal sealed class SettingsForm : Form
{
    private static readonly string[] FormatPresets =
    [
        LogSettings.DefaultFileNameFormat,
        "connections-%Y-%m-%d.jsonl",
        "&h-%Y-%m-%d_%H%M%S.jsonl",
        "&n-%Y-%m.jsonl",
    ];

    private readonly RadioButton _everyTime = new() { Text = "接続のたびに確認する", AutoSize = true };
    private readonly RadioButton _skip = new() { Text = "一度確認したら", AutoSize = true };
    private readonly ComboBox _minutes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };

    private readonly RadioButton _sourceBuiltIn = new() { Text = "内蔵 (Windows Hello で守る)", AutoSize = true };
    private readonly RadioButton _sourceKeePassXc = new() { Text = "KeePassXC (KeePassXC のロックと確認の画面で守る)", AutoSize = true };

    private readonly RadioButton _glassBands = new() { Text = "上と下の帯", AutoSize = true };
    private readonly RadioButton _glassOff = new() { Text = "使わない (いつもの見た目)", AutoSize = true };

    private readonly CheckBox _logEnabled = new() { Text = "接続ログを自動で取る", AutoSize = true };
    private readonly TextBox _logDirectory = new() { Width = 330 };
    private readonly ComboBox _logFormat = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 330 };
    private readonly Label _logPreview = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(440, 0), Margin = new Padding(0, 4, 0, 4) };
    private readonly string _defaultLogsDirectory;

    private readonly CheckBox _commandKeyOn = new() { Text = "ショートカットでコマンド入力欄を出す", AutoSize = true };
    private readonly HotKeyBox _commandKey = new() { Width = 220 };
    private readonly Func<HotKey, bool> _canUseKey;

    private readonly HostListLockKind _lock;

    /// <param name="canUseKey">そのショートカットを登録できるか (ほかのアプリが使っていれば false)。</param>
    public SettingsForm(AppSettings current, int builtInCount, string defaultLogsDirectory, HostListLockKind lockKind, Func<HotKey, bool> canUseKey)
    {
        _canUseKey = canUseKey;
        _lock = lockKind;
        _defaultLogsDirectory = defaultLogsDirectory;
        DefaultRdp = current.DefaultRdp.Clone();
        Log = current.Log.Clone().Normalize();
        Ui.SetupDialog(this, "設定");

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 4) };
        tabs.TabPages.Add(GeneralPage(current, builtInCount));
        tabs.TabPages.Add(ConnectionPage(current));
        tabs.TabPages.Add(LookPage(current));
        tabs.TabPages.Add(CommandPage(current));
        tabs.TabPages.Add(LogPage());

        AutoSize = false;
        ClientSize = new Size(520, 560);
        Controls.Add(tabs);
        Controls.Add(Ui.DialogButtons(this));
    }

    public bool ResetRequested { get; private set; }

    /// <summary>「起動時のロック…」が押されたか (設定を保存したあとで、ロックの画面を開く)。</summary>
    public bool LockRequested { get; private set; }

    public RdpOptions DefaultRdp { get; private set; }

    /// <summary>パスワードの保管先の既定。</summary>
    public CredentialSourceKind DefaultSource => _sourceKeePassXc.Checked ? CredentialSourceKind.KeePassXc : CredentialSourceKind.BuiltIn;

    public LogSettings Log { get; private set; }

    public int HelloSkipMinutes => _skip.Checked && _minutes.SelectedItem is int m ? m : 0;

    public GlassMode MainGlass => _glassOff.Checked ? GlassMode.Off : GlassMode.Bands;

    /// <summary>コマンド入力欄のショートカット。使わないなら空。</summary>
    public string CommandKey => _commandKeyOn.Checked ? _commandKey.Value.ToString() : "";

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && _commandKeyOn.Checked && !_canUseKey(_commandKey.Value))
        {
            Ui.Error(this, $"ショートカット {_commandKey.Value} は、ほかのアプリが使っています。\n「コマンド」のタブで別のキーを選ぶか、チェックを外してください。");
            ResetRequested = LockRequested = false;
            e.Cancel = true;
        }

        if (DialogResult == DialogResult.OK)
        {
            Log = ReadLog();
        }

        base.OnFormClosing(e);
    }

    private TabPage GeneralPage(AppSettings current, int builtInCount)
    {
        foreach (var m in AppSettings.AllowedHelloSkipMinutes.Where(m => m > 0))
        {
            _minutes.Items.Add(m);
        }

        _everyTime.Checked = current.HelloSkipMinutes == 0;
        _skip.Checked = current.HelloSkipMinutes > 0;
        _minutes.SelectedItem = current.HelloSkipMinutes > 0 ? current.HelloSkipMinutes : 5;
        _minutes.Enabled = _skip.Checked;
        // 2 つのラジオ ボタンは別のパネルに入っているので、WinForms は同じ組と見なさない。自分で片方だけにする
        _skip.CheckedChanged += (_, _) =>
        {
            _minutes.Enabled = _skip.Checked;
            if (_skip.Checked)
            {
                _everyTime.Checked = false;
            }
        };
        _everyTime.CheckedChanged += (_, _) =>
        {
            if (_everyTime.Checked)
            {
                _skip.Checked = false;
            }
        };

        // 2 つのラジオ ボタンは別の入れ物にある (上の CheckedChanged で片方だけにしている)
        var hello = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        hello.Controls.Add(_everyTime);
        var skipRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        skipRow.Controls.Add(_skip);
        skipRow.Controls.Add(_minutes);
        skipRow.Controls.Add(new Label { Text = "分は省略する", AutoSize = true, Padding = new Padding(0, 4, 0, 0) });
        hello.Controls.Add(skipRow);

        var reset = new Button { Text = "鍵を作り直す…", AutoSize = true };
        reset.Click += (_, _) =>
        {
            ResetRequested = true;
            DialogResult = DialogResult.OK;
        };

        var lockButton = new Button { Text = "起動時のロック…", AutoSize = true };
        lockButton.Click += (_, _) =>
        {
            LockRequested = true;
            DialogResult = DialogResult.OK;
        };
        var lockState = new Label
        {
            Text = _lock switch
            {
                HostListLockKind.HelloOrMasterPassword => "今: Hello かマスターパスワードで開く (ホスト一覧は暗号化済み)",
                HostListLockKind.WindowsHello => "今: Windows Hello だけで開く (ホスト一覧は暗号化済み)",
                HostListLockKind.MasterPassword => "今: マスターパスワードだけで開く (ホスト一覧は暗号化済み)",
                _ => "今: ロックしない (ホスト一覧は暗号化していません)",
            },
            AutoSize = true,
            Padding = new Padding(4, 6, 0, 0),
        };
        var lockRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        lockRow.Controls.Add(lockButton);
        lockRow.Controls.Add(lockState);

        return Ui.Page("全般",
            Ui.Caption("起動時のロック"),
            lockRow,
            Ui.Note("オンにすると、ホスト一覧 (ホスト名・IP アドレス・ユーザー名など) を暗号化し、起動のたびに Windows Hello かマスターパスワードで開きます。", 440),
            Ui.Caption("本人確認 (Windows Hello)"),
            hello,
            Ui.Note("省略するのは、接続のためにパスワードを取り出すときだけです。パスワードの保存や変更、エクスポートは毎回 Hello で確認します。省略中でも、ツールを閉じるか PC をロックしたら、次は必ず Hello を出します。", 440),
            Ui.Caption("内蔵の保管先"),
            new Label { Text = $"保存済み {builtInCount} 件", AutoSize = true },
            reset,
            Ui.Note("Windows の再インストールや Hello・PIN のリセットで鍵が消えたときに使います。内蔵に保存したパスワードはすべて消え、入れ直しになります。", 440),
            Ui.Note("内蔵の保存はこの PC 専用です。元のパスワードは KeePassXC などのパスワード マネージャーにも保管してください。", 440));
    }

    private TabPage ConnectionPage(AppSettings current)
    {
        var rdpSummary = new Label { AutoSize = true, Padding = new Padding(4, 6, 0, 0) };
        var rdpButton = new Button { Text = "接続の設定…", AutoSize = true };
        void UpdateRdpSummary() => rdpSummary.Text = $"最初の大きさ {DefaultRdp.DesktopWidth} × {DefaultRdp.DesktopHeight}、{DefaultRdp.ColorDepth} ビット";
        rdpButton.Click += (_, _) =>
        {
            using var form = new RdpOptionsForm("接続の既定の設定", DefaultRdp);
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                DefaultRdp = form.Options;
                UpdateRdpSummary();
            }
        };
        UpdateRdpSummary();
        var rdpRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        rdpRow.Controls.Add(rdpButton);
        rdpRow.Controls.Add(rdpSummary);

        _sourceKeePassXc.Checked = current.DefaultSource == CredentialSourceKind.KeePassXc;
        _sourceBuiltIn.Checked = !_sourceKeePassXc.Checked;
        var sources = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        sources.Controls.Add(_sourceBuiltIn);
        sources.Controls.Add(_sourceKeePassXc);

        return Ui.Page("接続",
            Ui.Caption("パスワードの保管先"),
            sources,
            Ui.Note("KeePassXC にすると、接続するときに KeePassXC のエントリからパスワードを取り出します。接続のたびの Windows Hello は出ません。KeePassXC の「ツール」→「設定」→「ブラウザー統合」で「ブラウザー統合を有効にする」をオンにして、エントリの URL を「rdp://ホスト名」にしておきます。", 440),
            Ui.Note("グループの画面の「接続の設定…」やホストの編集で、グループやホストごとにも決められます。内蔵に保存したパスワードは残るので、いつでも戻せます。", 440),
            Ui.Caption("接続の既定の設定"),
            rdpRow,
            Ui.Note("画面の大きさ、オーディオ、クリップボード、接続速度など。グループの画面の「接続の設定…」やホストの編集で、グループやホストごとの設定にもできます (決めていなければ、親のグループの設定かこの既定値を使います)。", 440));
    }

    private TabPage LookPage(AppSettings current)
    {
        _glassBands.Checked = current.MainGlass == GlassMode.Bands;
        _glassOff.Checked = current.MainGlass == GlassMode.Off;
        var glass = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        glass.Controls.AddRange([_glassBands, _glassOff]);

        return Ui.Page("見た目",
            Ui.Caption("ホスト一覧のすりガラス"),
            glass,
            Ui.Note("上と下の帯に、うしろの壁紙や窓が、ぼけて透けて見えます。一覧と詳細は透けません。", 440),
            Ui.Note("ほかの窓を使っている間は、透けずに 1 色になります。Windows の「透明効果」がオフのときや、バッテリーの節約中も同じです。", 440));
    }

    private TabPage CommandPage(AppSettings current)
    {
        _commandKeyOn.Checked = HotKey.TryParse(current.CommandKeyInUse, out var key);
        if (key is not null)
        {
            _commandKey.Value = key;
        }

        // 日本語と英語のどちらのキーボードでも同じ場所にあるキーを、押さなくても選べるようにしておく
        var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        row.Controls.Add(_commandKey);
        foreach (var text in new[] { HotKey.DefaultText, "Win+Shift+I" })
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) =>
            {
                if (HotKey.TryParse(text, out var preset))
                {
                    _commandKey.Value = preset;
                }
            };
            row.Controls.Add(button);
        }

        row.Enabled = _commandKeyOn.Checked;
        _commandKeyOn.CheckedChanged += (_, _) => row.Enabled = _commandKeyOn.Checked;

        return Ui.Page("コマンド",
            _commandKeyOn,
            Ui.Note("接続や切断を、キーボードだけで行う入力欄です。ほかのアプリを使っているときにも出せます。オフにしても、ホスト一覧の「コマンド」のボタンから出せます。", 440),
            Ui.Caption("ショートカット (欄を押してから、使いたいキーを押す)"),
            row,
            Ui.Note("文字と数字は、Ctrl・Alt・Shift のうち 2 つ以上と組み合わせます (Ctrl か Alt を含める)。Space と F1〜F24 (F12 を除く) は、Ctrl か Alt だけでも使えます。Win キーは、Ctrl・Alt・Shift のどれかと文字との組み合わせで使えます (Win+Shift+S など、Windows が使っているものは選べません)。", 440),
            Ui.Note("接続の設定の「キーの組み合わせ」を「リモート コンピューター」にしていると、リモートの画面を触っている間はショートカットが接続先に届いて、入力欄が出ないことがあります。Win キーを使うものは、とくにそうです。ほかの 2 つの設定なら、手元に届きます。", 440));
    }

    private TabPage LogPage()
    {
        _logEnabled.Checked = Log.Enabled;
        _logDirectory.Text = Log.Directory;
        _logDirectory.PlaceholderText = _defaultLogsDirectory;
        foreach (var preset in FormatPresets)
        {
            _logFormat.Items.Add(preset);
        }

        _logFormat.Text = Log.FileNameFormat;

        var browse = new Button { Text = "参照…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "接続ログの保存先",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                InitialDirectory = ConnectionLog.DirectoryFor(ReadLog(), _defaultLogsDirectory),
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _logDirectory.Text = dialog.SelectedPath;
            }
        };
        var resetDir = new Button { Text = "既定に戻す", AutoSize = true };
        resetDir.Click += (_, _) => _logDirectory.Text = "";
        var dirRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        dirRow.Controls.Add(_logDirectory);
        dirRow.Controls.Add(browse);

        var open = new Button { Text = "フォルダーを開く", AutoSize = true };
        open.Click += (_, _) =>
        {
            var dir = ConnectionLog.DirectoryFor(ReadLog(), _defaultLogsDirectory);
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Ui.Error(this, $"フォルダーを開けませんでした。\n{dir}");
            }
        };
        var dirButtons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        dirButtons.Controls.Add(resetDir);
        dirButtons.Controls.Add(open);

        _logDirectory.TextChanged += (_, _) => UpdatePreview();
        _logFormat.TextChanged += (_, _) => UpdatePreview();
        _logEnabled.CheckedChanged += (_, _) => UpdatePreview();
        UpdatePreview();

        return Ui.Page("ログ",
            _logEnabled,
            Ui.Note("いつ、どこに接続し、いつ切断したかを JSON Lines (1 行 1 件) で記録します。パスワードは書きません。起動時のロック中は、接続先 (ホスト名・アドレス・ユーザー名) も書かず、ホスト ID だけを残します (ファイル名の &h &n は ID の先頭 8 文字、&u &p は -)。", 440),
            Ui.Caption("保存先のフォルダー"),
            dirRow,
            dirButtons,
            Ui.Note("空欄なら既定の場所です。%USERPROFILE% などの環境変数も使えます。", 440),
            Ui.Caption("ファイル名 (記号で日時や接続先を入れられます)"),
            _logFormat,
            _logPreview,
            TokenTable(),
            Ui.Note(
                "日時は、その接続を始めた時刻です。1 回の接続の記録は、日付をまたいでも同じファイルに入ります。\n" +
                "時・分・秒 (%H %M %S) を入れると接続ごとに 1 ファイル、入れなければ同じファイルに追記していきます (既定は月ごとに 1 ファイル)。\n" +
                "ファイル名に使えない文字 (\\ / : * ? \" < > |) は _ に置き換えます。",
                440));
    }

    private static TableLayoutPanel TokenTable()
    {
        var table = new TableLayoutPanel
        {
            ColumnCount = 4,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 2, 0, 4),
        };
        var mono = new Font(FontFamily.GenericMonospace, SystemFonts.MessageBoxFont!.SizeInPoints);
        var half = (LogFileName.Tokens.Count + 1) / 2;
        for (var row = 0; row < half; row++)
        {
            for (var col = 0; col < 2; col++)
            {
                var i = row + (col * half);
                if (i >= LogFileName.Tokens.Count)
                {
                    continue;
                }

                var (token, meaning) = LogFileName.Tokens[i];
                table.Controls.Add(new Label { Text = token, AutoSize = true, UseMnemonic = false, Font = mono, Margin = new Padding(0, 1, 6, 1) }, col * 2, row);
                table.Controls.Add(new Label { Text = meaning, AutoSize = true, UseMnemonic = false, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 1, 18, 1) }, (col * 2) + 1, row);
            }
        }

        return table;
    }

    private LogSettings ReadLog() => new LogSettings
    {
        Enabled = _logEnabled.Checked,
        Directory = _logDirectory.Text,
        FileNameFormat = _logFormat.Text,
    }.Normalize();

    private void UpdatePreview()
    {
        var log = ReadLog();
        var name = LogFileName.Expand(log.FileNameFormat, DateTimeOffset.Now, "server01.example.local", "検証用", @"EXAMPLE\user", 3389);
        var kind = LogFileName.HasTimeOfDay(log.FileNameFormat) ? "接続ごとに 1 ファイル" : "同じファイルに追記";
        _logPreview.Text = log.Enabled
            ? $"例: {name}  ({kind})"
            : "ログを取りません。";
        _logDirectory.Enabled = _logFormat.Enabled = log.Enabled;
    }
}
