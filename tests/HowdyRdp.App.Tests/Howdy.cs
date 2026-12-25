using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HowdyRdp.App.Forms;
using HowdyRdp.App.KeePassXc;
using HowdyRdp.App.Rdp;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Tests;
using HowdyRdp.Core.Vault;

// 本物のマウスと画面を使うので、同時には動かさない
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HowdyRdp.App.Tests;

/// <summary>
/// 起動した howdy-rdp。画面は製品と同じ <see cref="MainForm"/> で、違うのは 2 つだけ:
/// 設定の置き場所が一時フォルダーなのと、Windows Hello と KeePassXC の代わりを使うこと (KeePassXC は本物も使える)。
/// </summary>
internal sealed class Howdy
{
    private static readonly Lock InitLock = new();
    private static bool _initialized;
    private static string? _stuck;

    private Howdy(MainForm main, HostRepository hosts, SettingsRepository settings, BuiltInVault vault, TestKeys keys, FakeKeePassXc keePassXc)
    {
        KeePassXc = keePassXc;
        Vault = vault;
        Keys = keys;
        Main = main;
        Hosts = hosts;
        Settings = settings;
        Windows = main.Get<SessionWindows>("_windows");
    }

    public MainForm Main { get; }

    public HostRepository Hosts { get; }

    public SettingsRepository Settings { get; }

    public SessionWindows Windows { get; }

    public BuiltInVault Vault { get; }

    /// <summary>Windows Hello の代わり (接続のパスワード用)。</summary>
    public TestKeys Keys { get; }

    /// <summary>KeePassXC の代わり。はじめは動いていない。</summary>
    public FakeKeePassXc KeePassXc { get; }

    /// <summary>Windows Hello の代わり (起動時のロック用。製品でも、パスワードとは別の鍵)。</summary>
    public IVaultKeyProvider LockKeys => Main.Get<IVaultKeyProvider>("_hostLockKeys");

    /// <summary>
    /// howdy-rdp を起動して test を画面のスレッドで動かし、終わったら閉じる。
    /// </summary>
    /// <param name="dir">設定の置き場所。同じものを渡すと「閉じて、もう一度起動した」ことになる。</param>
    /// <param name="seed">起動前に入れておくホストやグループ。</param>
    /// <param name="passwords">内蔵に保存しておくパスワード。</param>
    public static void Run(
        TempDir dir,
        Func<Howdy, Task> test,
        Action<HostRepository>? seed = null,
        IReadOnlyDictionary<Guid, string>? passwords = null,
        int timeoutSeconds = 240,
        bool realKeePassXc = false,
        [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (_stuck is { } stuck)
        {
            // 止まった画面が残っていると、あとのテストの結果は信用できない
            throw new InvalidOperationException($"前のテスト ({stuck}) が止まったままなので、動かしませんでした。");
        }

        var errors = new ConcurrentQueue<Exception>();
        TestLog.Write($"{name}: 始め");
        var thread = new Thread(() =>
        {
            Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, threadScope: true);
            Application.ThreadException += (_, e) => errors.Enqueue(e.Exception);
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var context = new ApplicationContext();
            SynchronizationContext.Current!.Post(async _ =>
            {
                try
                {
                    await RunOnUiThreadAsync(dir, test, seed, passwords, realKeePassXc);
                }
                catch (Exception ex)
                {
                    TestLog.Write($"{name}: 失敗 {ex.Message}");
                    Desktop.Shot($"失敗-{name}");
                    errors.Enqueue(ex);
                }
                finally
                {
                    TestLog.Write($"{name}: 片付け");
                    try
                    {
                        await CloseEverythingAsync();
                    }
                    catch (Exception ex)
                    {
                        errors.Enqueue(ex);
                    }

                    // 閉じた接続の片付けが終わるまで待つ (製品は片付けを待たずにプロセスを終えるが、ここでは次のテストが続くため)
                    TestLog.Write($"{name}: 片付けを待つ (残り {RdpTeardown.Current.Held})");
                    try
                    {
                        await Until(() => RdpTeardown.Current.Held == 0, "閉じた接続が片付いた状態", 30);
                    }
                    catch (TimeoutException ex)
                    {
                        errors.Enqueue(ex);
                    }

                    TestLog.Write($"{name}: 終わり");
                    context.ExitThread();
                }
            }, null);
            Application.Run(context);
            TestLog.Write($"{name}: 画面のスレッドが終わった");
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(timeoutSeconds)))
        {
            Desktop.Shot($"時間切れ-{name}");
            _stuck = name;
            var first = errors.TryPeek(out var cause) ? $"先に起きた失敗: {cause.Message}。" : "";
            throw new TimeoutException($"{timeoutSeconds} 秒で終わりませんでした。{first}出ている窓: {string.Join("、", Desktop.Windows().Select(Desktop.Describe))}");
        }

        if (errors.TryDequeue(out var error))
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    /// <summary>
    /// 製品と同じ終わり方 (<see cref="MainContext"/>) で動かす。終わるとこのプロセスも終わるので、別のプロセスから呼ぶ (<see cref="QuitProgram"/>)。
    /// </summary>
    public static void RunUntilQuit(TempDir dir, Func<Howdy, Task> test, Action<HostRepository> seed, IReadOnlyDictionary<Guid, string> passwords)
    {
        Initialize();
        var app = Create(dir, seed, Task.Run(() => CreateVaultAsync(dir, passwords)).GetAwaiter().GetResult());
        app.Main.Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(300);
                await test(app);
            }
            catch (Exception ex)
            {
                TestLog.Write($"終了のテスト: 失敗 {ex.Message}");
                Desktop.Shot("失敗-終了");
                Console.Error.WriteLine(ex);
                Environment.Exit(2);
            }
        };
        Application.Run(new MainContext(app.Main));
    }

    private static void Initialize()
    {
        lock (InitLock)
        {
            if (!_initialized)
            {
                // 製品の Main と同じ初期化 (HowdyRdp.App.csproj の拡大率の扱い、見た目、既定のフォント)
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.SetDefaultFont(new Font("Yu Gothic UI", 9f));
                TestLog.Write($"[環境] フォント {Control.DefaultFont.Name}、画面 {SystemInformation.VirtualScreen.Size}");
                _initialized = true;
            }
        }
    }

    /// <summary>パスワードを入れた内蔵の保存先を作る。</summary>
    private static async Task<(BuiltInVault Vault, TestKeys Keys)> CreateVaultAsync(TempDir dir, IReadOnlyDictionary<Guid, string>? passwords)
    {
        var keys = new TestKeys();
        var vault = new BuiltInVault(dir.Paths, keys);
        foreach (var (id, password) in passwords ?? new Dictionary<Guid, string>())
        {
            await vault.SetPasswordAsync(id, password);
        }

        return (vault, keys);
    }

    /// <summary>製品の Main と同じ組み立てで、ホスト一覧を作る (まだ出さない)。</summary>
    private static Howdy Create(TempDir dir, Action<HostRepository>? seed, (BuiltInVault Vault, TestKeys Keys) stored, bool realKeePassXc = false)
    {
        var (vault, keys) = stored;
        var settings = new SettingsRepository(dir.Paths);
        var hosts = new HostRepository(dir.Paths);
        seed?.Invoke(hosts);
        var keePassXc = new FakeKeePassXc { Running = false };
        var sources = new CredentialSourceRegistry([new BuiltInCredentialSource(vault), new KeePassXcCredentialSource(new KeePassXcLinks(hosts), realKeePassXc ? KeePassXcPipe.OpenAsync : keePassXc.OpenAsync)]);
        var log = new ConnectionLog(dir.Paths, settings.Current.Log, Ui.BuildVersion);
        var main = new MainForm(hosts, settings, vault, sources, log, new TestKeys());
        return new Howdy(main, hosts, settings, vault, keys, keePassXc);
    }

    private static async Task RunOnUiThreadAsync(TempDir dir, Func<Howdy, Task> test, Action<HostRepository>? seed, IReadOnlyDictionary<Guid, string>? passwords, bool realKeePassXc)
    {
        var app = Create(dir, seed, await CreateVaultAsync(dir, passwords), realKeePassXc);
        var main = app.Main;
        main.Show();
        if (int.TryParse(Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_SCALE"), out var scale))
        {
            Assert.Equal(scale * 96 / 100, main.DeviceDpi); // 拡大率を変えて試しているつもりが、変わっていないことのないように
        }

        await Task.Delay(300);
        await test(app);

        // 最後まで動いたら、製品と同じ閉じ方で閉じる (確認の画面が出ないよう、セッションは先に閉じる)
        await Desktop.FrontAsync(main);
        app.Windows.CloseAll();
        main.Close();
        await Task.Delay(200);
    }

    /// <summary>失敗したときも、出たままの確認の画面や窓を残さない (残すと、次のテストのじゃまになる)。</summary>
    private static async Task CloseEverythingAsync()
    {
        for (var i = 0; i < 20 && (Desktop.Dialogs().Count > 0 || Application.OpenForms.Count > 0); i++)
        {
            foreach (var dialog in Desktop.Dialogs())
            {
                Desktop.Press(dialog, 2);
            }

            await Task.Delay(100);
            foreach (var form in Application.OpenForms.Cast<Form>().Reverse().ToList())
            {
                TestLog.Write($"閉じる: {form.GetType().Name}「{form.Text}」");
                try
                {
                    if (form is SessionForm session)
                    {
                        session.CloseAll();
                    }
                    else if (form.Modal)
                    {
                        form.DialogResult = DialogResult.Cancel;
                    }
                    else if (form.Owner is null)
                    {
                        form.Close();
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                {
                    // 次の回でもう一度
                }
            }

            await Task.Delay(100);
        }
    }

    // ---- 待つ ----

    /// <summary>条件がそろうまで待つ。そろわなければ、何を待っていたかを付けて失敗にする。</summary>
    public static Task Until(Func<bool> condition, string what, int seconds = 10) => Until(condition, () => what, seconds);

    /// <param name="what">待っていたもの。失敗したときに読むので、そのときの値を入れられる。</param>
    public static async Task Until(Func<bool> condition, Func<string> what, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"{seconds} 秒待っても、{what()} になりませんでした。出ている窓: {string.Join("、", Desktop.Windows().Select(Desktop.Describe))}{string.Concat(Desktop.Dialogs().Select(d => $"{Environment.NewLine}画面の文: {Desktop.TextOf(d)}"))}");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>開いている画面を待って返す。</summary>
    public static async Task<T> FormOf<T>()
        where T : Form
    {
        await Until(() => Application.OpenForms.OfType<T>().Any(f => f.Visible), $"{typeof(T).Name} が開いた状態");
        await Task.Delay(200);
        return Application.OpenForms.OfType<T>().Last(f => f.Visible);
    }

    /// <summary>確認の画面 (OK / キャンセル) を待って、文字を読み、ボタンを押す。</summary>
    /// <param name="check">ボタンを押す前に、文字を確かめる (押すとプロセスが終わるとき)。</param>
    public static async Task<string> Answer(bool ok, int seconds = 10, Action<string>? check = null)
    {
        await Until(() => Desktop.Dialogs().Count > 0, "確認の画面が出た状態", seconds);
        await Task.Delay(200);
        var dialog = Desktop.Dialogs()[0];
        var text = Desktop.TextOf(dialog);
        check?.Invoke(text);

        // OK だけの画面では、OK の番号がキャンセルと同じ 2 になるので、ボタンの文字で押す
        if (!Desktop.PressButton(dialog, ok ? ["OK"] : ["Cancel", "キャンセル"]))
        {
            Desktop.Press(dialog, ok ? 1 : 2);
        }

        await Until(() => !Desktop.Exists(dialog), "確認の画面が閉じた状態");
        return text;
    }

    // ---- ホスト一覧 ----

    /// <summary>ホスト一覧の上のボタンを押す。</summary>
    public async Task ClickToolAsync(string text)
    {
        var item = Main.All<ToolStrip>().Where(t => t is not StatusStrip).SelectMany(t => t.Items.Cast<ToolStripItem>()).Single(i => i.Text == text);
        await Desktop.ClickAsync(item);
    }

    /// <summary>ホスト一覧で、そのホストの行を押して選ぶ。</summary>
    public async Task SelectInListAsync(HostEntry host)
    {
        var list = Main.All<HostListBox>().Single();
        var index = Enumerable.Range(0, list.Items.Count).Single(i => list.Items[i] is HostItemRow row && row.Host.Id == host.Id);
        var rect = list.GetItemRectangle(index);
        await Desktop.ClickAsync(list, new Point(rect.Left + 40, rect.Top + (rect.Height / 2)));
        await Until(() => list.SelectedHost?.Id == host.Id, $"一覧で {host.Title} が選ばれた状態");
    }

    /// <summary>ホスト一覧で、そのホストの行を右クリックする。</summary>
    public async Task RightClickInListAsync(HostEntry host)
    {
        var list = Main.All<HostListBox>().Single();
        var index = Enumerable.Range(0, list.Items.Count).Single(i => list.Items[i] is HostItemRow row && row.Host.Id == host.Id);
        var rect = list.GetItemRectangle(index);
        await Desktop.ClickAsync(list, new Point(rect.Left + 40, rect.Top + (rect.Height / 2)), button: MouseButtons.Right);
    }

    // ---- コマンド入力欄 ----

    /// <summary>出ているコマンド入力欄。出ていなければ null。</summary>
    public CommandBarForm? CommandBar => Main.Get<CommandBarForm?>("_commandBar") is { IsDisposed: false, Visible: true } bar ? bar : null;

    /// <summary>コマンド入力欄が出て、キーを受け取れるようになるのを待つ。</summary>
    public async Task<CommandBarForm> CommandBarAsync()
    {
        await Until(() => CommandBar is { } bar && Desktop.IsFront(bar), "コマンド入力欄が前に出た状態");
        return CommandBar!;
    }

    // ---- セッションのウィンドウ ----

    public static IReadOnlyList<SessionForm> SessionForms => Application.OpenForms.OfType<SessionForm>().Where(f => f.Visible).ToList();

    /// <summary>「セッションのウィンドウ」のボタンで、接続せずに開く。</summary>
    public async Task<SessionForm> OpenEmptyAsync()
    {
        await ClickToolAsync("セッションのウィンドウ");
        return await FormOf<SessionForm>();
    }

    public RdpSessionControl? SessionOf(HostEntry host, bool appOnly = false) => Windows.FindSession(host.Id, appOnly);

    /// <summary>接続先の確認の画面 (証明書を自分で作ったものなので出る) が出ていたら、使う人と同じように「はい」を押す。</summary>
    private static void AnswerServerWarning(HashSet<IntPtr> answered)
    {
        // 出た直後でボタンがまだないこともあるので、押せるまで見に行く
        foreach (var dialog in Desktop.Dialogs().Where(d => !answered.Contains(d)))
        {
            if (Desktop.PressButton(dialog, "Yes", "はい", "はい(Y)"))
            {
                answered.Add(dialog);
                TestLog.Write($"[確認の画面] {Desktop.Title(dialog)} → はい");
            }
        }
    }

    /// <summary>接続先に届くのを待つ (ログオンはまだのことが多い)。</summary>
    public async Task ReachedAsync(RdpSessionControl session)
    {
        var answered = new HashSet<IntPtr>();
        await Until(() =>
        {
            AnswerServerWarning(answered);
            return session.Get<bool>("_reached");
        }, $"{session.Host.Title} に届いた状態", 60);
    }

    /// <summary>ログオンまで終わるのを待つ。つながらずに終わったら、その理由で失敗にする。</summary>
    public async Task<RdpSessionControl> ConnectedAsync(HostEntry host, bool appOnly = false)
    {
        RdpSessionControl? session = null;
        var answered = new HashSet<IntPtr>();
        await Until(() =>
        {
            session = SessionOf(host, appOnly);

            AnswerServerWarning(answered);

            if (session is { IsActive: false, LastDisconnectReason: not 0 })
            {
                var overlay = session.Get<Label>("_overlay").Text;
                TestLog.Write($"接続先のセッション: {string.Join("、", RemoteSide.All())}");
                throw new InvalidOperationException($"{host.Title} につながりませんでした (理由 {session.LastDisconnectReason}、拡張 {session.LastExtendedReason}): {overlay}");
            }

            return session is { IsConnected: true };
        }, $"{host.Title} にログオンした状態", 90);
        TestLog.Write($"{host.Title} にログオンした。接続先のセッション: {string.Join("、", RemoteSide.All())}");
        await Task.Delay(500);
        return session!;
    }
}

/// <summary>テストの途中経過 (HOWDY_RDP_TEST_LOG のファイル)。止まったときに、どこまで進んだかが分かる。</summary>
internal static class TestLog
{
    private static readonly Lock WriteLock = new();
    private static readonly string? FileName = Environment.GetEnvironmentVariable("HOWDY_RDP_TEST_LOG");

    public static void Write(string text)
    {
        if (string.IsNullOrEmpty(FileName))
        {
            return;
        }

        lock (WriteLock)
        {
            File.AppendAllText(FileName, $"{DateTime.Now:HH:mm:ss.fff} {text.Replace("\r", "", StringComparison.Ordinal).Replace('\n', '/')}{Environment.NewLine}");
        }
    }
}

/// <summary>画面の部品の中を探す道具。</summary>
internal static class Peek
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>中にある部品をすべて (その型のものだけ)。</summary>
    public static IEnumerable<T> All<T>(this Control root)
        where T : Control =>
        root.Controls.Cast<Control>().SelectMany(c => (c is T t ? new[] { t } : Enumerable.Empty<T>()).Concat(c.All<T>()));

    /// <summary>中にある、その名前の型の部品 (HostTreePane の中の部品のように、外から見えない型のもの)。</summary>
    public static Control Part(this Control root, string typeName) =>
        root.All<Control>().Single(c => c.GetType().Name == typeName);

    /// <summary>外から見えない値を読む (読むだけ。書き換えはしない)。</summary>
    public static T Get<T>(this object target, string name)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetField(name, Any | BindingFlags.DeclaredOnly) is { } field)
            {
                return (T)field.GetValue(target)!;
            }

            if (type.GetProperty(name, Any | BindingFlags.DeclaredOnly) is { } property)
            {
                return (T)property.GetValue(target)!;
            }
        }

        throw new MissingMemberException(target.GetType().Name, name);
    }

    /// <summary>場所を返すだけの処理を呼ぶ。</summary>
    public static T Ask<T>(this object target, string method, params object[] args) =>
        (T)(target.GetType().GetMethod(method, Any) ?? throw new MissingMethodException(target.GetType().Name, method)).Invoke(target, args)!;
}

/// <summary>セッションのウィンドウの左のツリーを、マウスで使う。</summary>
internal sealed class TreeDriver(SessionForm form)
{
    public HostTreePane Pane { get; } = form.All<HostTreePane>().Single();

    public Control Canvas => Pane.Part("TreeCanvas");

    public IReadOnlyList<HostTreeRow> Rows => Canvas.Get<IReadOnlyList<HostTreeRow>>("Rows");

    public IReadOnlyList<HostEntry> VisibleHosts => Rows.Where(r => r.Host is not null).Select(r => r.Host!).ToList();

    public Rectangle RectOf(int row) => Canvas.Ask<Rectangle>("RowRect", row);

    public int IndexOf(HostEntry host) => IndexOf(r => r.Host?.Id == host.Id);

    public int IndexOf(HostGroup group) => IndexOf(r => r.Group?.Id == group.Id);

    private int IndexOf(Func<HostTreeRow, bool> match) =>
        Enumerable.Range(0, Rows.Count).Where(i => match(Rows[i])).DefaultIfEmpty(-1).First();

    public Task DoubleClickAsync(HostEntry host) => ClickRowAsync(IndexOf(host), twice: true);

    public Task ClickBandAsync(HostGroup group) => ClickRowAsync(IndexOf(group), twice: false);

    public Task RightClickAsync(HostEntry host) => ClickRowAsync(IndexOf(host), twice: false, MouseButtons.Right);

    /// <summary>右上の « か、たたんだ帯の » を押す。</summary>
    public Task ToggleAsync()
    {
        var part = Pane.Part(IsFolded ? "FoldedStrip" : "HeaderBar");
        var rect = part.Get<Rectangle>("ButtonRect");
        return Desktop.ClickAsync(part, new Point(rect.Left + (rect.Width / 2), rect.Top + (rect.Height / 2)));
    }

    public bool IsFolded => Pane.Part("FoldedStrip").Visible;

    /// <summary>右の境目をマウスで引いて、幅を変える。</summary>
    public async Task DragWidthAsync(int delta)
    {
        var grip = Pane.Part("SplitterGrip");
        var from = grip.PointToScreen(new Point(grip.Width / 2, grip.Height / 2));
        await Desktop.DragAsync(from, new Point(from.X + delta, from.Y));
    }

    private Task ClickRowAsync(int row, bool twice, MouseButtons button = MouseButtons.Left)
    {
        if (row < 0)
        {
            throw new InvalidOperationException("その行はツリーに出ていません。");
        }

        var rect = RectOf(row);
        return Desktop.ClickAsync(Canvas, new Point(rect.Width / 2, rect.Top + (rect.Height / 2)), twice, button);
    }
}
