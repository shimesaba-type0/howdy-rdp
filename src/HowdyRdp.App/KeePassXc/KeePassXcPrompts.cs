using HowdyRdp.App.Forms;
using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Models;

namespace HowdyRdp.App.KeePassXc;

/// <summary>KeePassXC から取り出すときの画面 (待っている間の小さなウィンドウと、エントリを選ぶ画面)。</summary>
internal sealed class KeePassXcPrompts(Form owner) : IKeePassXcPrompts
{
    /// <summary>すぐ済むとき (KeePassXC で記憶しているとき) に、ちらっと出て消えないように待つ時間。</summary>
    private const int ShowDelayMilliseconds = 700;

    public IDisposable ShowWaiting(HostEntry host, KeePassXcWait wait, Action cancel) => new Waiting(owner, host, wait, cancel);

    public KeePassXcChoice? Choose(HostEntry host, IReadOnlyList<KeePassXcLogin> logins)
    {
        using var form = new KeePassXcChooseForm(host.Title, logins);
        return form.ShowDialog(owner) == DialogResult.OK && form.Selected is { } login ? new KeePassXcChoice(login, form.Remember) : null;
    }

    private sealed class Waiting : IDisposable
    {
        private readonly System.Windows.Forms.Timer _delay = new() { Interval = ShowDelayMilliseconds };
        private KeePassXcWaitForm? _form;

        public Waiting(Form owner, HostEntry host, KeePassXcWait wait, Action cancel)
        {
            _delay.Tick += (_, _) =>
            {
                _delay.Stop();
                if (owner.IsDisposed)
                {
                    return;
                }

                _form = new KeePassXcWaitForm(host.Title, wait, cancel);
                _form.Show(owner);
            };
            _delay.Start();
        }

        public void Dispose()
        {
            _delay.Dispose();
            _form?.Finish();
        }
    }
}
