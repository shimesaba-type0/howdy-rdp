using HowdyRdp.Core.KeePassXc;

namespace HowdyRdp.App.Forms;

/// <summary>KeePassXC の画面で操作してもらうのを待つ間の、小さなウィンドウ。操作するのは KeePassXC のほうなので、前には出ない。</summary>
internal sealed class KeePassXcWaitForm : Form
{
    private readonly Action _cancel;
    private bool _finished;

    public KeePassXcWaitForm(string hostTitle, KeePassXcWait wait, Action cancel)
    {
        _cancel = cancel;
        Ui.SetupDialog(this, "KeePassXC を待っています");
        var stack = Ui.Stack();
        stack.Controls.Add(new Label { Text = $"{hostTitle} のパスワードを KeePassXC から取り出しています。", AutoSize = true, MaximumSize = new Size(400, 0), UseMnemonic = false });
        stack.Controls.Add(new Label
        {
            Text = wait switch
            {
                KeePassXcWait.Unlock => "KeePassXC のデータベースのロックを解除してください。",
                KeePassXcWait.Associate => "はじめてつなぐので、KeePassXC に確認の画面が出ています。名前 (例: howdy-rdp) を付けて、「アクセスを許可して保存」を押してください。",
                _ => "KeePassXC に確認の画面が出ていたら、使うエントリを許可してください。",
            },
            AutoSize = true,
            MaximumSize = new Size(400, 0),
            UseMnemonic = false,
            Margin = new Padding(3, 8, 3, 4),
        });
        stack.Controls.Add(Ui.Note("画面が見えないときは、タスク バーの KeePassXC を押してください。", 400));
        Controls.Add(stack);

        var stop = new Button { Text = "やめる", AutoSize = true, MinimumSize = new Size(88, 0) };
        stop.Click += (_, _) => Close();
        CancelButton = stop;
        var bottom = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        bottom.Controls.Add(stop);
        Controls.Add(bottom);
    }

    /// <summary>KeePassXC の画面から、入力の先を奪わない。</summary>
    protected override bool ShowWithoutActivation => true;

    /// <summary>待ち終わったので閉じる (やめたことにはしない)。</summary>
    public void Finish()
    {
        _finished = true;
        if (!IsDisposed)
        {
            Close();
            Dispose();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (!_finished)
        {
            _finished = true;
            _cancel();
        }
    }
}
