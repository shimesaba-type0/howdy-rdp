using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using KeePassXcProbe;

// KeePassXC の本物を相手に、rdp:// のエントリからパスワードを取り出せるかを試す。データはすべてテスト用。
Console.OutputEncoding = Encoding.UTF8;
var app = args[0];
var work = Directory.CreateDirectory(args[1]).FullName;
const string Master = "test-master-password";
var pipeName = "org.keepassxc.KeePassXC.BrowserServer_" + Environment.UserName;
var failures = 0;

// ---- テスト用のデータベース ----
(string Title, string Url, string User, string Password, string? Extra, bool Expired)[] entries =
[
    ("web01", "rdp://web01.example.com", @"EXAMPLE\taro", "pw-web01", null, false),
    ("domain-wide", "rdp://example.com", @"EXAMPLE\admin", "pw-domain", null, false),
    ("server01", "rdp://server01", "taro", "pw-server01", null, false),
    ("ip", "rdp://192.0.2.10", "taro", "pw-ip", null, false),
    ("ip-port", "rdp://192.0.2.11:3390", "taro", "pw-ip-port", null, false),
    ("https", "https://web02.example.net", "taro", "pw-https", null, false),
    ("no-scheme", "web03.example.net", "taro", "pw-noscheme", null, false),
    ("underscore", "rdp://srv_04", "taro", "pw-underscore", null, false),
    ("ipv6", "rdp://[2001:db8::5]", "taro", "pw-ipv6", null, false),
    ("db-1", "rdp://db01.corp.local", @"CORP\user1", "pw-db-1", null, false),
    ("db-2", "rdp://db01.corp.local", @"CORP\user2", "pw-db-2", null, false),
    ("upper", "rdp://WEB05.Example.org", "taro", "pw-upper", null, false),
    ("extra-url", "https://portal.example.edu", "taro", "pw-extra", "rdp://web06.example.edu", false),
    ("symbols", "rdp://sym.example.info", "太郎", "p\"w\\<>&'{}^`|日本語😀", null, false),
    ("short-suffix", "rdp://app.example.biz", "taro", "pw-app", null, false),
    ("old", "rdp://old.example.org", "taro", "pw-old", null, true),
    ("no-url", "", "taro", "pw-nourl", null, false),
    ("reference", "rdp://ref.example.org", "taro", "{REF:P@T:web01}", null, false),
    ("slash", "rdp://slash.example.org/", "taro", "pw-slash", null, false),
];
var uuids = entries.Select(_ => Guid.NewGuid().ToByteArray()).ToArray();
string UuidOf(string title) => Convert.ToHexStringLower(uuids[Array.FindIndex(entries, e => e.Title == title)]);
MakeDatabase("base.kdbx");

string? id = null;
var idKey = Convert.ToBase64String(new Box().PublicKey);

await Section("1. ブラウザー統合がオフ (既定) のとき", async () =>
{
    using var k = await StartAsync("off", "base.kdbx", browser: false);
    Console.WriteLine($"  パイプ: [{string.Join(", ", Pipes())}]");
    Check("パイプがない", Pipes().Length == 0);
});

await Section("2. 関連付けと、取り出しの確認画面", async () =>
{
    File.Copy(At("base.kdbx"), At("assoc.kdbx"));
    using var k = await StartAsync("assoc", "assoc.kdbx");
    Console.WriteLine($"  パイプ: [{string.Join(", ", Pipes())}]");
    using var c = await Client.ConnectAsync(PipeName());
    Console.WriteLine($"  パイプの相手: {Process.GetProcessById(c.ServerProcessId).MainModule?.FileName}");
    Console.WriteLine($"  パイプに触れる人: {c.Sddl}");
    Console.WriteLine($"  鍵の交換: {(await c.HandshakeAsync()).ToJsonString()}");

    var before = await c.SendAsync(Logins("rdp://web01.example.com"));
    Console.WriteLine($"  関連付けの前に聞く: {before.ToJsonString()}");
    Check("関連付けの前は断られる", before["entries"] is null);

    var asking = c.SendAsync(new JsonObject { ["action"] = "associate", ["key"] = c.TransportKey, ["idKey"] = idKey });
    var dialog = await Screen.WaitForAsync(k.Process, "Save and allow access", 20) ?? throw new InvalidOperationException("関連付けの画面が出ません");
    Console.WriteLine("  関連付けの画面:");
    Screen.Dump(dialog);
    Screen.Type(Screen.Find(dialog, ControlType.Edit, null)!, "howdy-rdp-test");
    Screen.Press(Screen.Find(dialog, ControlType.Button, "Save and allow access")!);
    var associated = await asking;
    Console.WriteLine($"  返事: {associated.ToJsonString()}");
    id = (string?)associated["id"];
    Check("関連付けできた", id == "howdy-rdp-test");

    for (var i = 1; i <= 2; i++)
    {
        var (reply, seen) = await AskWithDialog(k, c, "rdp://web01.example.com", "Allow access to entries", remember: false, dump: i == 1);
        Console.WriteLine($"  {i} 回目 (許可だけ): 画面が出た={seen} {Short(reply)}");
        Check($"{i} 回目も確認画面が出て、取り出せる", seen && Short(reply).Contains("pw-web01"));
    }

    var (denied, _) = await AskWithDialog(k, c, "rdp://web01.example.com", "Deny All", remember: false);
    Console.WriteLine($"  断ったとき: {denied.ToJsonString()}");
    var (remembered, _) = await AskWithDialog(k, c, "rdp://web01.example.com", "Allow access to entries", remember: true);
    Console.WriteLine($"  記憶して許可: {Short(remembered)}");
    var (after, again) = await AskWithDialog(k, c, "rdp://web01.example.com", "Allow access to entries", remember: false, wait: 6);
    Console.WriteLine($"  そのあと: 画面が出た={again} {Short(after)}");
    Check("記憶したら、もう聞かれない", !again && Short(after).Contains("pw-web01"));
    var (byUuid, uuidAsked) = await AskWithDialog(k, c, "keepassxc://by-uuid/" + UuidOf("db-2"), "Allow access to entries", remember: false, dump: true);
    Console.WriteLine($"  名指し (by-uuid): 画面が出た={uuidAsked} {Short(byUuid)}");
    await Task.Delay(3000);
});

await Section("3. KeePassXC を開き直したあと、別のつながりから、保存した ID と鍵だけで使えるか", async () =>
{
    using var k = await StartAsync("again", "assoc.kdbx");
    using var c = await Client.ConnectAsync(PipeName());
    await c.HandshakeAsync();
    var wrong = await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = Convert.ToBase64String(new Box().PublicKey) });
    Console.WriteLine($"  違う鍵: {wrong.ToJsonString()}");
    var ok = await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = idKey });
    Console.WriteLine($"  正しい鍵: {ok.ToJsonString()}");
    Check("保存した ID と鍵で通る", (string?)ok["success"] == "true");
    var (reply, seen) = await AskWithDialog(k, c, "rdp://web01.example.com", "Allow access to entries", remember: false, wait: 6);
    Console.WriteLine($"  記憶したホスト: 画面が出た={seen} {Short(reply)}");
    Check("開き直しても記憶が残る", !seen && Short(reply).Contains("pw-web01"));
});

await Section("4. URL の当たり方 (確認画面を出さない設定で)", async () =>
{
    using var k = await StartAsync("match", "assoc.kdbx", always: true);
    using var c = await Client.ConnectAsync(PipeName());
    await c.HandshakeAsync();
    await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = idKey });
    foreach (var url in new[]
    {
        "rdp://web01.example.com", "rdp://web01.example.com:3390", "rdp://web09.example.com", "rdp://WEB01.EXAMPLE.COM", "rdp://web01",
        "rdp://server01", "rdp://SERVER01", "rdp://xserver01", "rdp://server01.corp.local", "rdp://192.0.2.10", "rdp://192.0.2.1", "rdp://192.0.2.10:3390",
        "rdp://192.0.2.11", "rdp://192.0.2.11:3390", "rdp://web02.example.net", "rdp://web03.example.net", "rdp://srv_04", "rdp://[2001:db8::5]",
        "rdp://db01.corp.local", "rdp://web05.example.org", "rdp://web06.example.edu", "rdp://sym.example.info", "rdp://app.example.biz", "rdp://myapp.example.biz",
        "rdp://old.example.org", "rdp://ref.example.org", "rdp://slash.example.org",
        "keepassxc://by-uuid/" + UuidOf("db-2"), "keepassxc://by-uuid/" + UuidOf("old"),
        "keepassxc://by-uuid/00000000000000000000000000000000",
    })
    {
        Console.WriteLine($"  {url,-60} {Short(await c.SendAsync(Logins(url)))}");
    }

    Check("記号と日本語もそのまま", Short(await c.SendAsync(Logins("rdp://sym.example.info"))).Contains(entries.First(e => e.Title == "symbols").Password));
    Check("短いコンピューター名", Short(await c.SendAsync(Logins("rdp://server01"))).Contains("pw-server01"));
    Check("IP アドレス", Short(await c.SendAsync(Logins("rdp://192.0.2.10"))).Contains("pw-ip"));

    Console.WriteLine($"  get-database-entries (一覧): {(await c.SendAsync(new JsonObject { ["action"] = "get-database-entries" })).ToJsonString()}");
    Console.WriteLine($"  lock-database: {(await c.SendAsync(new JsonObject { ["action"] = "lock-database" })).ToJsonString()}");
    await Task.Delay(1000);
    Console.WriteLine($"  ロックさせたあと: {(await c.SendAsync(Logins("rdp://server01"))).ToJsonString()}");
});

await Section("4b. URL のないエントリを名指し", async () =>
{
    using var k = await StartAsync("nourl", "assoc.kdbx", always: true);
    using var c = await Client.ConnectAsync(PipeName());
    await c.HandshakeAsync();
    await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = idKey });
    try
    {
        Console.WriteLine($"  {Short(await c.SendAsync(Logins("keepassxc://by-uuid/" + UuidOf("no-url"))))}");
    }
    catch (EndOfStreamException)
    {
        var exited = k.Process.WaitForExit(5000);
        Console.WriteLine($"  つながりが切れた。KeePassXC が終わった={exited} コード={(exited ? k.Process.ExitCode.ToString("X8") : "-")}");
    }
});

await Section("5. ロック中", async () =>
{
    using var k = await StartAsync("locked", "assoc.kdbx", always: true, unlocked: false);
    using var c = await Client.ConnectAsync(PipeName());
    await c.HandshakeAsync();
    Console.WriteLine($"  解除を求めずに聞く: {(await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = idKey })).ToJsonString()}");
    var windows = Screen.Windows(k.Process).Length;
    Console.WriteLine($"  解除を求めて聞く: {(await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = idKey }, triggerUnlock: true)).ToJsonString()}");
    await Task.Delay(2000);
    Console.WriteLine($"  窓の数 {windows} → {Screen.Windows(k.Process).Length}");
    var w = await Screen.WaitForAsync(k.Process, "Unlock", 10) ?? throw new InvalidOperationException("解除の画面が出ません");
    Screen.Dump(w, 40);
    Screen.Type(Screen.Find(w, ControlType.Edit, null)!, Master);
    Screen.Press(Screen.Find(w, ControlType.Button, "Unlock")!);
    var signal = await c.WaitSignalAsync("database-unlocked", 20);
    Console.WriteLine($"  解除の知らせが届いた: {signal}");
    await c.SendAsync(new JsonObject { ["action"] = "test-associate", ["id"] = id, ["key"] = idKey });
    var reply = await c.SendAsync(Logins("rdp://server01"));
    Console.WriteLine($"  解除のあと: {Short(reply)}");
    Check("解除を求めて、解除のあとに取り出せる", signal && Short(reply).Contains("pw-server01"));
});

Console.WriteLine(failures == 0 ? "すべて期待どおり" : $"期待と違うもの {failures} 件");
return failures == 0 ? 0 : 1;

// ---- 道具 ----
string At(string name) => Path.Combine(work, name);

string[] Pipes() => Directory.GetFiles(@"\\.\pipe\").Where(p => p.Contains("KeePassXC.BrowserServer", StringComparison.OrdinalIgnoreCase)).ToArray();

string PipeName()
{
    var found = Pipes().FirstOrDefault(p => p.EndsWith(pipeName, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("パイプがありません");
    return found[@"\\.\pipe\".Length..];
}

void Check(string what, bool ok)
{
    Console.WriteLine($"  {(ok ? "OK" : "NG")}: {what}");
    failures += ok ? 0 : 1;
}

async Task Section(string title, Func<Task> body)
{
    Console.WriteLine($"\n== {title}");
    try
    {
        await Task.Run(body).WaitAsync(TimeSpan.FromSeconds(90));
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"  NG: {ex}");
        foreach (var p in Process.GetProcessesByName("KeePassXC"))
        {
            foreach (var w in Screen.Dialogs(p))
            {
                Console.WriteLine("    そのときの画面:");
                Screen.Dump(w);
            }
        }
    }
    finally
    {
        foreach (var p in Process.GetProcessesByName("KeePassXC"))
        {
            p.Kill();
            p.WaitForExit();
        }
    }
}

JsonObject Logins(string url) => new()
{
    ["action"] = "get-logins", ["url"] = url, ["keys"] = new JsonArray(new JsonObject { ["id"] = id, ["key"] = idKey }),
};

string Short(JsonObject reply) => reply["entries"] is JsonArray list
    ? $"{list.Count} 件: " + string.Join(" | ", list.Select(e => $"{e!["name"]} / {e["login"]} / {e["password"]}{(e["expired"] is null ? "" : " (期限切れ)")}"))
    : $"なし (error {reply["errorCode"]}: {reply["error"]})";

async Task<(JsonObject Reply, bool Seen)> AskWithDialog(Keeper k, Client c, string url, string button, bool remember, bool dump = false, int wait = 12)
{
    var asking = c.SendAsync(Logins(url), seconds: 25);
    var dialog = await Screen.WaitForAsync(k.Process, button, wait, orUntil: asking);
    if (dialog is null)
    {
        if (!asking.IsCompleted)
        {
            Console.WriteLine("    返事も、待っているボタンもない。そのときの画面:");
            foreach (var w in Screen.Dialogs(k.Process))
            {
                Screen.Dump(w);
            }
        }

        return (await asking, false);
    }

    if (dump)
    {
        Console.WriteLine("    確認画面:");
        Screen.Dump(dialog);
    }

    if (remember)
    {
        Screen.Toggle(Screen.Find(dialog, ControlType.CheckBox, "Remember access to checked entries") ?? Screen.Find(dialog, ControlType.CheckBox, "Remember")!);
    }

    Screen.Press(Screen.Find(dialog, ControlType.Button, button)!);
    return (await asking, true);
}

async Task<Keeper> StartAsync(string name, string database, bool browser = true, bool always = false, bool unlocked = true)
{
    File.WriteAllText(At(name + ".ini"), $"""
        [General]
        UpdateCheckMessageShown=true
        SingleInstance=false
        [GUI]
        Language=en_US
        CheckForUpdates=false
        [Browser]
        Enabled={(browser ? "true" : "false")}
        UpdateBinaryPath=false
        AlwaysAllowAccess={(always ? "true" : "false")}
        """);
    var start = new ProcessStartInfo(Path.Combine(app, "KeePassXC.exe")) { UseShellExecute = false, RedirectStandardInput = true };
    foreach (var a in new[] { "--config", At(name + ".ini"), "--localconfig", At(name + ".local.ini") })
    {
        start.ArgumentList.Add(a);
    }

    if (unlocked)
    {
        start.ArgumentList.Add("--pw-stdin");
    }

    start.ArgumentList.Add(At(database));
    var process = Process.Start(start)!;
    if (unlocked)
    {
        process.StandardInput.WriteLine(Master);
    }

    process.StandardInput.Close();
    var until = DateTime.UtcNow.AddSeconds(40);
    // データベースを開き終わる (窓の名前が変わる) まで待つ
    while (!process.HasExited && DateTime.UtcNow < until
        && !(process.MainWindowTitle.StartsWith(unlocked ? "probe" : Path.GetFileName(database), StringComparison.Ordinal) && (!browser || Pipes().Length > 0)))
    {
        await Task.Delay(200);
        process.Refresh();
    }

    if (process.HasExited)
    {
        throw new InvalidOperationException($"KeePassXC がすぐ終わりました (コード {process.ExitCode})");
    }

    await Task.Delay(1000);
    Console.WriteLine($"  KeePassXC の窓: {process.MainWindowTitle}");
    return new Keeper(process);
}

void MakeDatabase(string name)
{
    var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n<KeePassFile><Meta><Generator>probe</Generator><DatabaseName>probe</DatabaseName></Meta><Root><Group>");
    xml.Append($"<UUID>{Convert.ToBase64String(Guid.NewGuid().ToByteArray())}</UUID><Name>Root</Name>");
    for (var i = 0; i < entries.Length; i++)
    {
        var e = entries[i];
        void Add(string key, string value) => xml.Append($"<String><Key>{key}</Key><Value>{SecurityElement.Escape(value)}</Value></String>");
        xml.Append($"<Entry><UUID>{Convert.ToBase64String(uuids[i])}</UUID>");
        if (e.Expired)
        {
            xml.Append("<Times><Expires>True</Expires><ExpiryTime>2020-01-01T00:00:00Z</ExpiryTime></Times>");
        }

        Add("Title", e.Title);
        Add("UserName", e.User);
        Add("Password", e.Password);
        Add("URL", e.Url);
        if (e.Extra is not null)
        {
            Add("KP2A_URL", e.Extra);
        }

        xml.Append("</Entry>");
    }

    xml.Append("</Group></Root></KeePassFile>");
    File.WriteAllText(At("base.xml"), xml.ToString(), new UTF8Encoding(false));
    var start = new ProcessStartInfo(Path.Combine(app, "keepassxc-cli.exe")) { UseShellExecute = false, RedirectStandardInput = true };
    foreach (var a in new[] { "import", "--set-password", At("base.xml"), At(name) })
    {
        start.ArgumentList.Add(a);
    }

    using var cli = Process.Start(start)!;
    cli.StandardInput.WriteLine(Master);
    cli.StandardInput.WriteLine(Master);
    cli.StandardInput.Close();
    cli.WaitForExit();
    if (!File.Exists(At(name)))
    {
        throw new InvalidOperationException($"データベースを作れません (コード {cli.ExitCode})");
    }
}

internal sealed record Keeper(Process Process) : IDisposable
{
    public void Dispose()
    {
        // ふつうに閉じる (保存の確認が出ないことも見る)
        Process.CloseMainWindow();
        if (!Process.WaitForExit(8000))
        {
            Console.WriteLine("  (閉じても残ったので止めた)");
            Process.Kill();
            Process.WaitForExit();
        }
    }
}
