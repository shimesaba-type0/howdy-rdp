using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.App.Forms;

/// <summary>ホストの追加・編集。保管先が内蔵ならパスワード欄、KeePassXC なら照合する URL を出す。</summary>
internal sealed class HostEditForm : Form
{
    private readonly TextBox _displayName = new() { Width = 340 };
    private readonly TextBox _hostName = new() { Width = 250 };
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 3389, Width = 80 };
    private readonly ErrorProvider _errors = new() { BlinkStyle = ErrorBlinkStyle.NeverBlink };
    private readonly Label _hostError = new() { AutoSize = true, MaximumSize = new Size(360, 0), ForeColor = Color.Firebrick, Visible = false, Margin = new Padding(0, 2, 0, 0) };
    private readonly TextBox _userName = new() { Width = 340, PlaceholderText = @"DOMAIN\user または user" };
    private readonly ComboBox _source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly TextBox _password = new() { Width = 340, UseSystemPasswordChar = true };
    private readonly CheckBox _showPassword = new() { Text = "表示", AutoSize = true };
    private readonly Panel _builtInPanel = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Panel _keePassPanel = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Label _keePassUrl = new() { AutoSize = true };
    private readonly Label _passwordNote;
    private readonly RadioButton _useDefaults = new() { Text = "親の設定を使う", AutoSize = true };
    private readonly RadioButton _useCustom = new() { Text = "このホストだけの設定を使う", AutoSize = true };
    private readonly Button _customButton = new() { Text = "接続の設定…", AutoSize = true };
    private readonly Label _rdpSummary = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly ComboBox _group = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly PictureBox _colorSwatch = new() { Size = new Size(20, 20), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 5, 4, 0) };
    private readonly Label _colorText = new() { AutoSize = true, Padding = new Padding(0, 6, 8, 0) };
    private readonly Button _colorButton = new() { Text = "色…", AutoSize = true };
    private readonly TextBox _tags = new() { Width = 360, PlaceholderText = "例: 本番, AD, 監視 (「,」か「、」で区切る)" };
    private readonly TextBox _notes = new()
    {
        Width = 360,
        Height = 72,
        Multiline = true,
        AcceptsReturn = true,
        ScrollBars = ScrollBars.Vertical,
        MaxLength = HostEntry.MaxNotesLength,
        PlaceholderText = "用途、担当、注意点など (ホスト一覧の右の詳細に全文が出ます)",
    };
    private readonly Label _appsSummary = new() { AutoSize = true, MaximumSize = new Size(380, 0), UseMnemonic = false, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 6, 8, 0) };
    private readonly Button _appsButton = new() { Text = "アプリの一覧…", AutoSize = true };
    private List<RemoteAppEntry> _apps;
    private readonly RdpOptions _defaults;
    private readonly HostRepository? _repo;
    private RdpOptions? _custom;
    private string? _color;

    public HostEditForm(HostEntry? existing, bool hasStoredPassword, RdpOptions defaults, HostRepository? hosts = null, Guid? initialGroup = null)
    {
        Host = existing?.Clone() ?? new HostEntry { GroupId = initialGroup };
        _defaults = defaults;
        _repo = hosts;
        _color = HostColors.Normalize(Host.Color);
        _group.Width = 240;
        _group.Items.Add(new GroupItem(null, "(グループなし)"));
        foreach (var g in hosts?.OrderedGroups ?? [])
        {
            _group.Items.Add(new GroupItem(g, hosts!.PathOf(g)));
        }

        _group.SelectedItem = _group.Items.Cast<GroupItem>().FirstOrDefault(i => i.Group?.Id == Host.GroupId) ?? _group.Items[0];
        _group.SelectedIndexChanged += (_, _) =>
        {
            UpdateColor();
            UpdateRdpSummary();
        };
        _colorButton.Click += (_, _) => PickColor();
        _custom = Host.Rdp?.Clone();
        _apps = [.. Host.Apps.Select(a => a.Clone())];
        IsNew = existing is null;
        Ui.SetupDialog(this, IsNew ? "ホストの追加" : "ホストの編集");

        // KeePassXC 連携は v1 の後に作る。それまでは、すでに KeePassXC にしてあるホストのときだけ選択肢に出す
        foreach (var kind in Enum.GetValues<CredentialSourceKind>())
        {
            if (kind == CredentialSourceKind.BuiltIn || kind == Host.Source)
            {
                _source.Items.Add(new SourceItem(kind));
            }
        }

        _displayName.Text = Host.DisplayName;
        _hostName.Text = Host.HostName;
        _port.Value = Math.Clamp(Host.Port, 1, 65535);
        _userName.Text = Host.UserName;
        _notes.Text = Host.Notes ?? "";
        _tags.Text = HostTags.Format(Host.Tags);
        _tags.TextChanged += (_, _) => UpdateColor();
        _source.SelectedItem = _source.Items.Cast<SourceItem>().First(i => i.Kind == Host.Source);

        _password.PlaceholderText = hasStoredPassword ? "保存済み (変えるときだけ入力)" : "";
        _passwordNote = Ui.Note(hasStoredPassword
            ? "入力して「保存」を押すと Windows Hello で確認し、暗号化して保存し直します。空欄なら今のパスワードのままです。"
            : "「保存」を押すと Windows Hello で確認し、暗号化してから保存します。空欄なら接続するときに聞きます。");
        _passwordNote.Text += "\n内蔵の保存はこの PC 専用です。PC が壊れたり替わったりすると取り出せないので、" +
            "元のパスワードは KeePassXC などのパスワード マネージャーにも保管してください。";

        _showPassword.CheckedChanged += (_, _) => _password.UseSystemPasswordChar = !_showPassword.Checked;
        _hostName.TextChanged += (_, _) =>
        {
            UpdateKeePassUrl();
            ShowHostError(_hostName.TextLength == 0 ? null : HostAddress.Parse(_hostName.Text).Error);
        };
        _hostName.Leave += (_, _) => SplitPort();
        _source.SelectedIndexChanged += (_, _) => UpdateSourcePanels();

        var layout = Ui.Stack();
        layout.Controls.Add(Ui.Caption("表示名"));
        layout.Controls.Add(_displayName);

        var hostRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        var hostCol = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty };
        hostCol.Controls.Add(Ui.Caption("ホスト名か IP アドレス (「:ポート」をつけるとポートの欄に移します)"));
        hostCol.Controls.Add(_hostName);
        var portCol = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty };
        portCol.Controls.Add(Ui.Caption("ポート"));
        portCol.Controls.Add(_port);
        hostRow.Controls.Add(hostCol);
        hostRow.Controls.Add(portCol);
        layout.Controls.Add(hostRow);
        layout.Controls.Add(_hostError);

        layout.Controls.Add(Ui.Caption("ユーザー名"));
        layout.Controls.Add(_userName);
        layout.Controls.Add(Ui.Caption("タグ (本番・開発・AD・監視 など、いくつでも。色はホスト一覧の「タグの色…」で決めます)"));
        layout.Controls.Add(_tags);
        layout.Controls.Add(Ui.Note($"色が付くのは 1 ホスト {HostTags.MaxColored} 個まで (色つきが先頭に並びます)。ホストの線の色は、ホストの色を決めていなければ、色つきタグの 1 個目の色です。", 380));

        layout.Controls.Add(Ui.Caption("グループとホストの色"));
        var groupRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        groupRow.Controls.Add(_group);
        groupRow.Controls.Add(new Label { Width = 12 });
        groupRow.Controls.Add(_colorSwatch);
        groupRow.Controls.Add(_colorText);
        groupRow.Controls.Add(_colorButton);
        layout.Controls.Add(groupRow);
        UpdateColor();

        layout.Controls.Add(Ui.Caption("パスワードの保管先"));
        layout.Controls.Add(_source);

        var builtIn = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        builtIn.Controls.Add(Ui.Caption("パスワード"));
        var pwRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        pwRow.Controls.Add(_password);
        pwRow.Controls.Add(_showPassword);
        builtIn.Controls.Add(pwRow);
        builtIn.Controls.Add(_passwordNote);
        _builtInPanel.Controls.Add(builtIn);

        var keePass = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty, WrapContents = false };
        keePass.Controls.Add(Ui.Caption("KeePassXC のエントリ (URL で照合)"));
        keePass.Controls.Add(_keePassUrl);
        keePass.Controls.Add(Ui.Note("KeePassXC 側で、このホストのエントリの URL をこの値にしておきます。KeePassXC との連携は v1 の後に作ります。今は内蔵に切り替えてください。"));
        _keePassPanel.Controls.Add(keePass);

        layout.Controls.Add(_builtInPanel);
        layout.Controls.Add(_keePassPanel);

        layout.Controls.Add(Ui.Caption("接続の設定 (画面・ローカル リソース・エクスペリエンス)"));
        _useDefaults.Checked = _custom is null;
        _useCustom.Checked = _custom is not null;
        _useCustom.CheckedChanged += (_, _) => UpdateRdpSummary();
        _customButton.Click += (_, _) => EditCustomOptions();
        // ラジオボタンは、すぐ上の入れ物が同じものどうしで 1 つだけ選べる。
        // 2 つを同じ表に直接入れ、ボタンは隣の列に置く (行ごとに入れ物を分けると、両方選べてしまう)
        var rdpChoice = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty };
        rdpChoice.Controls.Add(_useDefaults, 0, 0);
        rdpChoice.SetColumnSpan(_useDefaults, 2);
        rdpChoice.Controls.Add(_useCustom, 0, 1);
        rdpChoice.Controls.Add(_customButton, 1, 1);
        layout.Controls.Add(rdpChoice);
        layout.Controls.Add(_rdpSummary);

        layout.Controls.Add(Ui.Caption("アプリだけ接続 (接続先のアプリを、手元のデスクトップに別の窓で開く)"));
        _appsButton.Click += (_, _) => EditApps();
        var appsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        appsRow.Controls.Add(_appsButton);
        appsRow.Controls.Add(_appsSummary);
        layout.Controls.Add(appsRow);
        UpdateAppsSummary();

        layout.Controls.Add(Ui.Caption("メモ"));
        layout.Controls.Add(_notes);

        // ホストの Id。起動時のロック中は、接続ログに接続先の代わりにこの Id が残るので、照合できるように見せる
        layout.Controls.Add(Ui.Caption("ホスト ID (接続ログの hostId と同じ。ロック中のログのファイル名には先頭 8 文字が入ります)"));
        var idBox = new TextBox
        {
            Text = Host.Id.ToString("D"),
            ReadOnly = true,
            Width = 290,
            Font = new Font(FontFamily.GenericMonospace, SystemFonts.MessageBoxFont!.SizeInPoints),
            Margin = new Padding(0, 4, 6, 0),
        };
        var shortId = new Label { Text = $"短い ID: {HostEntry.ShortIdOf(Host.Id)}", AutoSize = true, Padding = new Padding(0, 7, 8, 0) };
        var copyId = new Button { Text = "コピー", AutoSize = true };
        copyId.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(Host.Id.ToString("D"));
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // クリップボードを使えないときは何もしない
            }
        };
        var idRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        idRow.Controls.Add(idBox);
        idRow.Controls.Add(shortId);
        idRow.Controls.Add(copyId);
        layout.Controls.Add(idRow);

        Controls.Add(layout);
        Controls.Add(Ui.DialogButtons(this));

        UpdateKeePassUrl();
        UpdateSourcePanels();
        UpdateRdpSummary();
    }

    public HostEntry Host { get; }

    public bool IsNew { get; }

    /// <summary>入力されたパスワード。空なら変更なし。</summary>
    public string NewPassword => _password.Text;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && !ValidateAndApply())
        {
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    private bool ValidateAndApply()
    {
        var address = HostAddress.Parse(_hostName.Text);
        if (!address.IsValid)
        {
            ShowHostError(address.Error);
            _hostName.Focus();
            _hostName.SelectAll();
            return false;
        }

        // 「ホスト:ポート」と入れたら、ポートの欄に移す (RDP コントロールにはホストとポートを分けて渡す)
        var host = address.Host;
        if (address.Port is { } port)
        {
            _port.Value = port;
            _hostName.Text = host;
        }

        Host.DisplayName = _displayName.Text.Trim();
        Host.HostName = host;
        Host.Port = (int)_port.Value;
        Host.UserName = _userName.Text.Trim();
        Host.Source = ((SourceItem)_source.SelectedItem!).Kind;
        Host.Rdp = _useCustom.Checked ? (_custom ?? Inherited().OptionsOr(_defaults)).Clone() : null;
        Host.GroupId = ((GroupItem?)_group.SelectedItem)?.Group?.Id;
        Host.Color = _color;
        Host.Tags = HostTags.Parse(_tags.Text);
        Host.Notes = _notes.Text;
        Host.Apps = [.. _apps.Select(a => a.Clone())];
        return true;
    }

    /// <summary>「ホスト:ポート」と入れて欄を離れたら、その場でポートの欄に移す。</summary>
    private void SplitPort()
    {
        var address = HostAddress.Parse(_hostName.Text);
        if (address.IsValid && (address.Port is not null || address.Host != _hostName.Text))
        {
            if (address.Port is { } port)
            {
                _port.Value = port;
            }

            _hostName.Text = address.Host;
        }
    }

    private void PickColor()
    {
        using var picker = new ColorPickerForm($"ホストの色 - {(_displayName.Text.Trim().Length > 0 ? _displayName.Text.Trim() : _hostName.Text.Trim())}", _color, "タグかグループの色を使う");
        if (picker.ShowDialog(this) == DialogResult.OK)
        {
            _color = picker.Selected;
            UpdateColor();
        }
    }

    private void UpdateColor()
    {
        var group = ((GroupItem?)_group.SelectedItem)?.Group;
        var groupColor = _repo?.ColorOfGroup(group) ?? HostColors.Normalize(group?.Color);
        var tag = _repo is null ? default : HostTags.Arrange(HostTags.Parse(_tags.Text), _repo.ColorOfTag).FirstOrDefault(t => t.Color is not null);
        var effective = _color ?? tag.Color ?? groupColor;
        _colorSwatch.Image?.Dispose();
        _colorSwatch.Image = Ui.Swatch(effective, 20);
        _colorText.Text = _color is not null ? $"このホストの色: {HostColors.NameOf(_color)}"
            : tag.Color is not null ? $"タグ「{tag.Name}」の色: {HostColors.NameOf(tag.Color)}"
            : groupColor is not null ? $"グループの色: {HostColors.NameOf(groupColor)}"
            : "色なし";
    }

    private void EditCustomOptions()
    {
        // 初めて決めるときは、今受け継いでいる設定から始める
        using var form = new RdpOptionsForm($"接続の設定 - {(_displayName.Text.Trim().Length > 0 ? _displayName.Text.Trim() : _hostName.Text.Trim())}", _custom ?? Inherited().OptionsOr(_defaults));
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _custom = form.Options;
            _useCustom.Checked = true;
        }

        UpdateRdpSummary();
    }

    private void EditApps()
    {
        var title = _displayName.Text.Trim().Length > 0 ? _displayName.Text.Trim() : _hostName.Text.Trim();
        using var form = new RemoteAppsForm(title, _apps);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _apps = [.. form.Apps.Select(a => a.Clone())];
            UpdateAppsSummary();
        }
    }

    private void UpdateAppsSummary() =>
        _appsSummary.Text = _apps.Count == 0
            ? "登録なし (使わないなら、このままで大丈夫です)"
            : $"{_apps.Count} 個: {string.Join("、", _apps.Take(3).Select(a => a.Title))}{(_apps.Count > 3 ? " ほか" : "")}";

    /// <summary>選んでいるグループから受け継ぐ設定の出どころ (グループなしなら全体の既定値)。</summary>
    private RdpSource Inherited() =>
        _repo?.InheritedRdpOf((_group.SelectedItem as GroupItem)?.Group?.Id) ?? RdpSource.Defaults;

    private void UpdateRdpSummary()
    {
        var inherited = Inherited();
        _useDefaults.Text = $"親の設定を使う (今は{inherited.Describe()})";
        _customButton.Enabled = _useCustom.Checked;
        var o = _useCustom.Checked ? (_custom ?? inherited.OptionsOr(_defaults)) : inherited.OptionsOr(_defaults);
        _rdpSummary.Text = $"{o.DesktopWidth} × {o.DesktopHeight}、{o.ColorDepth} ビット";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _errors.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>接続先の欄の横 (アイコン) と下 (文字) にエラーを出す。null なら消す。</summary>
    private void ShowHostError(string? error)
    {
        _errors.SetError(_hostName, error ?? "");
        _hostError.Text = error ?? "";
        _hostError.Visible = error is not null;
    }

    private void UpdateKeePassUrl() => _keePassUrl.Text = $"rdp://{_hostName.Text.Trim()}";

    private void UpdateSourcePanels()
    {
        var kind = ((SourceItem?)_source.SelectedItem)?.Kind ?? CredentialSourceKind.BuiltIn;
        _builtInPanel.Visible = kind == CredentialSourceKind.BuiltIn;
        _keePassPanel.Visible = kind == CredentialSourceKind.KeePassXc;
    }

    private sealed record GroupItem(HostGroup? Group, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record SourceItem(CredentialSourceKind Kind)
    {
        public override string ToString() => CredentialSourceRegistry.DisplayNameOf(Kind);
    }
}
