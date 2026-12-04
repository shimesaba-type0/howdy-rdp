using HowdyRdp.App.Forms;
using HowdyRdp.App.Hello;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        // 想定外の例外でも「ハンドルされない例外」の画面ではなく、ふつうのエラーとして出す
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowError(e.Exception);

        var paths = AppPaths.Default();
        var settings = new SettingsRepository(paths);
        var hosts = new HostRepository(paths);
        var vault = new BuiltInVault(paths, new WindowsHelloKeyProvider())
        {
            SkipDuration = TimeSpan.FromMinutes(settings.Current.HelloSkipMinutes),
        };
        var sources = new CredentialSourceRegistry(
        [
            new BuiltInCredentialSource(vault),
            new KeePassXcCredentialSource(),
        ]);

        var log = new ConnectionLog(paths, settings.Current.Log, Ui.BuildVersion);

        Application.Run(new MainForm(hosts, settings, vault, sources, log));
    }

    private static void ShowError(Exception ex)
    {
        var message = RdpSessionControl.IsComFailure(ex)
            ? $"RDP コントロールでエラーが起きました。\nこのセッションは閉じて、もう一度接続してください。\n\n{ex.Message}"
            : $"想定外のエラーが起きました。\n\n{ex.GetType().Name}: {ex.Message}";
        try
        {
            Ui.Error(Form.ActiveForm, message);
        }
        catch (Exception)
        {
            // エラー表示に失敗しても、アプリは止めない
        }
    }
}
