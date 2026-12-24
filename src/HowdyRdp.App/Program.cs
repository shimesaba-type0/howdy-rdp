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
        var hostLockKeys = new WindowsHelloKeyProvider(WindowsHelloKeyProvider.HostListKeyName);
        var hosts = OpenHosts(paths, settings, hostLockKeys);
        if (hosts is null)
        {
            return;
        }

        var vault = new BuiltInVault(paths, new WindowsHelloKeyProvider())
        {
            SkipDuration = TimeSpan.FromMinutes(settings.Current.HelloSkipMinutes),
        };
        var sources = new CredentialSourceRegistry(
        [
            new BuiltInCredentialSource(vault),
            new KeePassXcCredentialSource(),
        ]);

        var log = new ConnectionLog(paths, settings.Current.Log, Ui.BuildVersion)
        {
            // 起動時のロック中は、ログに接続先 (ホスト名・アドレス・ユーザー名) を書かない
            HideTarget = hosts.Lock != HostListLockKind.None,
        };

        try
        {
            Application.Run(new MainContext(new MainForm(hosts, settings, vault, sources, log, hostLockKeys)));
        }
        finally
        {
            hosts.Dispose();
        }
    }

    /// <summary>ホスト一覧を閉じても、接続の切断が終わるまでは終わらない (途中で終わると、片付けで固まることがある)。</summary>
    private sealed class MainContext(MainForm main) : ApplicationContext(main)
    {
        protected override void OnMainFormClosed(object? sender, EventArgs e) =>
            RdpTeardown.Current.WhenDone(ExitThreadCore, giveUp: () => Environment.Exit(0));
    }

    /// <summary>ホスト一覧を開く。起動時のロックがあれば、Hello かマスターパスワードで開く。開かずにやめたら null。</summary>
    private static HostRepository? OpenHosts(AppPaths paths, SettingsRepository settings, WindowsHelloKeyProvider hostLockKeys)
    {
        LockedHostFile? header;
        try
        {
            header = HostListLock.ReadHeader(paths.HostsFile);
            if (header is null)
            {
                return new HostRepository(paths);
            }
        }
        catch (Exception ex) when (ex is HostListUnlockException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            Ui.Error(null, $"ホスト一覧のファイルを読めませんでした。\n{paths.HostsFile}\n\n{ex.Message}");
            return null;
        }

        using var unlock = new UnlockForm(
            paths,
            header,
            hostLockKeys,
            settings.Current.PreferHelloAtUnlock,
            prefer =>
            {
                var current = settings.Current;
                current.PreferHelloAtUnlock = prefer;
                try
                {
                    settings.Save(current);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 設定が書けなくても、ロック画面は続ける
                }
            });
        if (unlock.ShowDialog() != DialogResult.OK || unlock.Repository is null)
        {
            return null;
        }

        if (unlock.StartedEmpty)
        {
            Ui.Info(
                null,
                "空のホスト一覧で起動します。\n「バックアップ」→「インポート」で、エクスポートしたバックアップから戻してください。\n\n" +
                $"ロックしたホスト一覧は、次の名前で残しました:\n{unlock.SetAsidePath}");
        }

        return unlock.Repository;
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
