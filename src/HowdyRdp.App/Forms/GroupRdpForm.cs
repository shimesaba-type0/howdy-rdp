using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>
/// グループの接続の設定と、パスワードの保管先。「親の設定を使う」か「このグループだけの設定を使う」かを選ぶ。
/// このグループだけの設定にすると、中のグループとホストのうち親の設定を使うものも、その設定を使う。
/// </summary>
internal sealed class GroupRdpForm : Form
{
    private readonly RadioButton _useParent = new() { AutoSize = true };
    private readonly RadioButton _useOwn = new() { Text = "このグループだけの設定を使う", AutoSize = true };
    private readonly Button _ownButton = new() { Text = "接続の設定…", AutoSize = true };
    private readonly Label _summary = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly HostGroup _group;
    private readonly RdpSource _inherited;
    private readonly RdpOptions _defaults;
    private readonly CredentialSourceBox _source;
    private RdpOptions? _own;

    /// <param name="group">設定するグループ。</param>
    /// <param name="inherited">親から受け継ぐ設定の出どころ (親がなければ全体の既定値)。</param>
    /// <param name="defaults">全体の既定値。</param>
    /// <param name="inheritedSource">親から受け継ぐパスワードの保管先 (親がなければ全体の既定)。</param>
    public GroupRdpForm(HostGroup group, RdpSource inherited, RdpOptions defaults, CredentialSourceChoice inheritedSource)
    {
        _group = group;
        _inherited = inherited;
        _defaults = defaults;
        _own = group.Rdp?.Clone();
        _source = new CredentialSourceBox(group.Source, inheritedSource) { Width = 400 };
        Ui.SetupDialog(this, "グループの接続の設定");

        _useParent.Text = $"親の設定を使う (今は{inherited.Describe()})";
        _useParent.Checked = _own is null;
        _useOwn.Checked = _own is not null;
        _useOwn.CheckedChanged += (_, _) => UpdateSummary();
        _ownButton.Click += (_, _) => EditOwn();

        // ラジオボタンは同じ入れ物の中で 1 つだけ選べる。2 つを同じ表に入れ、ボタンは隣の列に置く (ホストの編集と同じ形)
        var choice = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty };
        choice.Controls.Add(_useParent, 0, 0);
        choice.SetColumnSpan(_useParent, 2);
        choice.Controls.Add(_useOwn, 0, 1);
        choice.Controls.Add(_ownButton, 1, 1);

        var stack = Ui.Stack();
        stack.Controls.Add(Ui.Caption($"グループ「{group.Name}」の接続の設定 (画面・ローカル リソース・エクスペリエンス)"));
        stack.Controls.Add(choice);
        stack.Controls.Add(_summary);
        stack.Controls.Add(Ui.Caption("パスワードの保管先"));
        stack.Controls.Add(_source);
        stack.Controls.Add(Ui.Note(
            "このグループの中のグループとホストのうち、「親の設定を使う」ものは、ここの設定を使います。" +
            "ユーザー名とパスワードそのものは、ホストごとです。",
            400));
        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "OK"));

        UpdateSummary();
    }

    /// <summary>OK を押したときの設定。null なら親の設定を使う。</summary>
    public RdpOptions? Rdp => _useOwn.Checked ? (_own ?? _inherited.OptionsOr(_defaults)).Clone() : null;

    /// <summary>OK を押したときのパスワードの保管先。null なら親の設定を使う。</summary>
    public CredentialSourceKind? Source => _source.Own;

    private void EditOwn()
    {
        // 初めて決めるときは、今受け継いでいる設定から始める
        using var form = new RdpOptionsForm($"接続の設定 - {_group.Name}", _own ?? _inherited.OptionsOr(_defaults));
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _own = form.Options;
            _useOwn.Checked = true;
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        _ownButton.Enabled = _useOwn.Checked;
        var o = _useOwn.Checked ? (_own ?? _inherited.OptionsOr(_defaults)) : _inherited.OptionsOr(_defaults);
        _summary.Text = $"{o.DesktopWidth} × {o.DesktopHeight}、{o.ColorDepth} ビット";
    }
}
