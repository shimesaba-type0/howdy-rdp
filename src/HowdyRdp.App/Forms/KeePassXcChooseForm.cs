using HowdyRdp.Core.KeePassXc;

namespace HowdyRdp.App.Forms;

/// <summary>KeePassXC の複数のエントリが当たったとき、どれを使うか選んでもらう。パスワードは出さない。</summary>
internal sealed class KeePassXcChooseForm : Form
{
    private readonly ListView _list = new()
    {
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        Size = new Size(500, 180),
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };

    private readonly CheckBox _remember = new() { Text = "このホストでは、次からもこのエントリを使う", AutoSize = true };

    public KeePassXcChooseForm(string hostTitle, IReadOnlyList<KeePassXcLogin> logins)
    {
        Ui.SetupDialog(this, "KeePassXC のエントリを選ぶ");
        _list.Columns.Add("タイトル", 170);
        _list.Columns.Add("ユーザー名", 170);
        _list.Columns.Add("グループ", 135);
        foreach (var login in logins)
        {
            _list.Items.Add(new ListViewItem([login.Title, login.UserName, login.Group]) { Tag = login });
        }

        _list.Items[0].Selected = true;
        _list.ItemActivate += (_, _) => DialogResult = DialogResult.OK;

        var stack = Ui.Stack();
        stack.Controls.Add(new Label { Text = logins.Count == 1
            ? $"{hostTitle} に、このエントリを使ってよいですか? 前に選んだエントリが見つからないか、ユーザー名のドメインの書き方がホストと違います。"
            : $"{hostTitle} に使えるエントリが、KeePassXC に {logins.Count} 件あります。どれで接続しますか?", AutoSize = true, MaximumSize = new Size(500, 0), UseMnemonic = false, Margin = new Padding(3, 0, 3, 8) });
        stack.Controls.Add(_list);
        stack.Controls.Add(_remember);
        stack.Controls.Add(Ui.Note("ホストにユーザー名を入れておくと、同じユーザー名のエントリだけに絞れます。", 500));
        Controls.Add(stack);
        Controls.Add(Ui.DialogButtons(this, "接続"));
        ActiveControl = _list;
    }

    public KeePassXcLogin? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as KeePassXcLogin : null;

    public bool Remember => _remember.Checked;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && Selected is null)
        {
            Ui.Error(this, "エントリを選んでください。");
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }
}
