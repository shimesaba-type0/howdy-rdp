using HowdyRdp.Core.Tests;

namespace HowdyRdp.App.Tests;

/// <summary>
/// 接続したまま howdy-rdp を終了するところまでを、1 つのプロセスとして動かす
/// (<see cref="ClosingTests.QuittingWhileConnected_EndsTheProcess"/> が、プロセスがちゃんと終わるかを外から見る)。
/// </summary>
internal static class QuitProgram
{
    public static string Exe => Path.ChangeExtension(typeof(QuitProgram).Assembly.Location, ".exe");

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not [("QuitDesktop" or "QuitApps") and var way] || !Target.Ready)
        {
            return 1;
        }

        var host = Target.Host(1);
        using var dir = new TempDir();
        Howdy.RunUntilQuit(dir, async app =>
        {
            if (way == "QuitApps")
            {
                await AppOnlyConnectionTests.OpenAppAsync(app, host);
            }
            else
            {
                await new TreeDriver(await app.OpenEmptyAsync()).DoubleClickAsync(host);
                await app.ConnectedAsync(host);
            }

            TestLog.Write($"{way} 1 回目 (待ち 0 ms、ログオン 済み)");
            app.Main.BeginInvoke(app.Main.Close);
            Assert.Contains("すべて切断して終了しますか?", await Howdy.Answer(ok: true));
        }, hosts => hosts.Upsert(host), new Dictionary<Guid, string> { [host.Id] = Target.Password });
        return 0;
    }
}
