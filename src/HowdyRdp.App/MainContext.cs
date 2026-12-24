using HowdyRdp.App.Rdp;

namespace HowdyRdp.App;

/// <summary>ホスト一覧を閉じたら howdy-rdp を終える。閉じた接続の片付けが残っているときの終え方は <see cref="RdpTeardown.Quit"/>。</summary>
internal sealed class MainContext(Form main) : ApplicationContext(main)
{
    protected override void OnMainFormClosed(object? sender, EventArgs e) => RdpTeardown.Current.Quit(ExitThreadCore);
}
