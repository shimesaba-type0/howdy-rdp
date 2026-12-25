using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.Forms;

/// <summary>パスワードの保管先を選ぶ欄 (グループとホスト)。いちばん上は「親の設定を使う (今は…)」。</summary>
internal sealed class CredentialSourceBox : ComboBox
{
    private CredentialSourceChoice _inherited;
    private bool _updating;

    public CredentialSourceBox(CredentialSourceKind? own, CredentialSourceChoice inherited)
    {
        _inherited = inherited;
        DropDownStyle = ComboBoxStyle.DropDownList;
        Width = 340;
        Items.Add(new Choice(null, InheritedText()));
        foreach (var kind in Enum.GetValues<CredentialSourceKind>())
        {
            Items.Add(new Choice(kind, TextOf(kind)));
        }

        SelectedItem = Items.Cast<Choice>().First(c => c.Kind == own);
    }

    /// <summary>選んだものが変わった (親の説明を書き直しただけのときは出ない)。</summary>
    public event EventHandler? OwnChanged;

    /// <summary>ここだけの保管先。null なら親の設定を使う。</summary>
    public CredentialSourceKind? Own => (SelectedItem as Choice)?.Kind;

    /// <summary>実際に使う保管先。</summary>
    public CredentialSourceKind Effective => Own ?? _inherited.Kind;

    /// <summary>画面に出す名前。何で守るかも出す。</summary>
    public static string TextOf(CredentialSourceKind kind) => kind == CredentialSourceKind.BuiltIn
        ? $"{CredentialSourceRegistry.DisplayNameOf(kind)} (Windows Hello)"
        : CredentialSourceRegistry.DisplayNameOf(kind);

    /// <summary>親 (選んでいるグループ) が変わった。</summary>
    public void SetInherited(CredentialSourceChoice inherited)
    {
        _inherited = inherited;
        _updating = true;
        var selected = SelectedIndex;
        Items[0] = new Choice(null, InheritedText());
        SelectedIndex = selected;
        _updating = false;
        OwnChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        if (!_updating)
        {
            OwnChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private string InheritedText() => $"親の設定を使う (今は{_inherited.Describe()}: {CredentialSourceRegistry.DisplayNameOf(_inherited.Kind)})";

    private sealed record Choice(CredentialSourceKind? Kind, string Text)
    {
        public override string ToString() => Text;
    }
}
