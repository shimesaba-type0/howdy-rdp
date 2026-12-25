using System.Text;
using HowdyRdp.Core.Connecting;
using HowdyRdp.Core.Credentials;
using HowdyRdp.Core.KeePassXc;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

/// <summary>パスワードの保管先 (内蔵か KeePassXC か) の、全体 → 親 → 子 → ホストの受け継ぎ。</summary>
public class CredentialSourceSettingsTests
{
    private const CredentialSourceKind BuiltIn = CredentialSourceKind.BuiltIn;
    private const CredentialSourceKind KeePassXc = CredentialSourceKind.KeePassXc;

    [Fact]
    public void Source_ComesFromTheNearestPlace()
    {
        using var dir = new TempDir();
        using var repo = new HostRepository(dir.Paths);
        var parent = repo.AddGroup("親");
        var child = repo.AddGroup("子", null, parent.Id);
        var host = new HostEntry { HostName = "a.example.invalid", GroupId = child.Id };
        repo.Upsert(host);

        Assert.Equal(new CredentialSourceChoice(BuiltIn, RdpSourceKind.Defaults), repo.SourceOf(host, BuiltIn));
        Assert.Equal(new CredentialSourceChoice(KeePassXc, RdpSourceKind.Defaults), repo.SourceOf(host, KeePassXc));

        Assert.True(repo.SetGroupSource(parent.Id, KeePassXc));
        Assert.Equal(KeePassXc, repo.SourceOf(host, BuiltIn).Kind);
        Assert.Equal("グループ「親」の設定", repo.SourceOf(host, BuiltIn).Describe());

        repo.SetGroupSource(child.Id, BuiltIn);
        Assert.Equal("グループ「子」の設定", repo.SourceOf(host, KeePassXc).Describe());
        Assert.Equal(BuiltIn, repo.SourceOf(host, KeePassXc).Kind);

        host.OwnSource = KeePassXc;
        Assert.Equal(new CredentialSourceChoice(KeePassXc, RdpSourceKind.Host), repo.SourceOf(host, BuiltIn));
        host.OwnSource = BuiltIn;
        Assert.Equal(new CredentialSourceChoice(BuiltIn, RdpSourceKind.Host), repo.SourceOf(host, KeePassXc));

        Assert.True(repo.SetGroupSource(parent.Id, null));
        Assert.False(repo.SetGroupSource(parent.Id, null));
    }

    [Fact]
    public void Choices_SurviveSaving()
    {
        using var dir = new TempDir();
        var hosts = new[] { (CredentialSourceKind?)null, BuiltIn, KeePassXc }.Select(own => new HostEntry { HostName = $"{own}.example.invalid", OwnSource = own }).ToList();
        using (var repo = new HostRepository(dir.Paths))
        {
            var group = repo.AddGroup("G");
            repo.SetGroupSource(group.Id, KeePassXc);
            hosts[2].KeePassXcEntry = "entry-id";
            hosts.ForEach(repo.Upsert);
            repo.SetKeePassXcLink([1, 2, 3]);
        }

        using var loaded = new HostRepository(dir.Paths);
        Assert.Equal(hosts.Select(h => h.OwnSource), hosts.Select(h => loaded.Find(h.Id)!.OwnSource));
        Assert.Equal("entry-id", loaded.Find(hosts[2].Id)!.KeePassXcEntry);
        Assert.Equal(KeePassXc, Assert.Single(loaded.Groups).Source);
        Assert.Equal([1, 2, 3], loaded.KeePassXcLink!);
    }

    /// <summary>1.1.0 までのファイル。HasOwnSource がない。内蔵のホストは親の設定を使い、KeePassXC にしてあったホストはそのまま。</summary>
    [Fact]
    public void OldFiles_Inherit()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Paths.HostsFile, """
            { "Version": 1, "Hosts": [
              { "Id": "11111111-1111-1111-1111-111111111111", "HostName": "a.example.invalid", "Source": "BuiltIn", "KeePassXcUrl": "rdp://a.example.invalid" },
              { "Id": "22222222-2222-2222-2222-222222222222", "HostName": "b.example.invalid", "Source": "KeePassXc", "KeePassXcUrl": "rdp://b.example.invalid" } ] }
            """);

        using var repo = new HostRepository(dir.Paths);

        Assert.Null(repo.Find(Guid.Parse("11111111-1111-1111-1111-111111111111"))!.OwnSource);
        Assert.Equal(KeePassXc, repo.Find(Guid.Parse("22222222-2222-2222-2222-222222222222"))!.OwnSource);
        Assert.Equal(BuiltIn, new AppSettings().DefaultSource);
    }

    /// <summary>1.1.0 に戻しても開けるように、保管先の項目はいつも、前からある値で書く。</summary>
    [Fact]
    public void Inheriting_IsWrittenAsBuiltIn()
    {
        using var dir = new TempDir();
        using var repo = new HostRepository(dir.Paths);
        repo.Upsert(new HostEntry { HostName = "a.example.invalid" });

        var json = File.ReadAllText(dir.Paths.HostsFile);

        Assert.Contains("\"BuiltIn\"", json);
        Assert.DoesNotContain("keePassXcLink", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("keePassXcEntry", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StartupLock_AlsoEncryptsTheLink()
    {
        using var dir = new TempDir();
        using var repo = new HostRepository(dir.Paths);
        var link = Encoding.ASCII.GetBytes("keepassxc-link-bytes");
        repo.SetKeePassXcLink(link);
        Assert.Contains(Convert.ToBase64String(link), File.ReadAllText(dir.Paths.HostsFile));

        repo.SetLock(await HostListLock.CreateAsync(HostListLockKind.MasterPassword, new string('a', 40), null));

        foreach (var file in Directory.GetFiles(dir.Path, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(Convert.ToBase64String(link), File.ReadAllText(file));
        }

        Assert.Equal(link, repo.KeePassXcLink);
    }

    [Fact]
    public void Backup_HasTheDefault_AndOldBackupsKeepTheCurrentOne()
    {
        var current = new AppSettings { DefaultSource = KeePassXc };
        var target = new AppSettings();
        BackupSettings.From(current, HostListLockKind.None).ApplyTo(target, _ => true);
        Assert.Equal(KeePassXc, target.DefaultSource);

        new BackupSettings { DefaultSource = null }.ApplyTo(target, _ => true);
        Assert.Equal(KeePassXc, target.DefaultSource);
    }

    private sealed class Flow : IDisposable
    {
        private readonly TempDir _dir = new();

        public Flow()
        {
            Vault = new BuiltInVault(_dir.Paths, new FakeKeyProvider());
            Hosts = new HostRepository(_dir.Paths);
            Log = new ConnectionLog(_dir.Paths);
            var sources = new CredentialSourceRegistry([new BuiltInCredentialSource(Vault), new KeePassXcCredentialSource(new FakeLinks(), Server.OpenAsync) { Prompts = null }]);
            Connect = new ConnectFlow(Hosts, sources, Vault, Log, defaultSource: () => Default);
            Editor = new HostEditor(Hosts, Vault, Log, () => Default);
            Hosts.Upsert(Host);
        }

        public CredentialSourceKind Default { get; set; } = KeePassXc;

        public FakeKeePassXc Server { get; } = new();

        public BuiltInVault Vault { get; }

        public HostRepository Hosts { get; }

        public ConnectionLog Log { get; }

        public ConnectFlow Connect { get; }

        public HostEditor Editor { get; }

        public HostEntry Host { get; } = new() { HostName = "web-01.example.invalid", UserName = "" };

        public string LogText() => string.Join("\n", Directory.Exists(Log.Directory) ? Directory.GetFiles(Log.Directory).Select(File.ReadAllText) : []);

        public void Dispose()
        {
            Hosts.Dispose();
            _dir.Dispose();
        }
    }

    private sealed class NoPrompts : IConnectPrompts
    {
        public PasswordAnswer? AskPassword(HostEntry host) => throw new InvalidOperationException("聞かないはず");

        public bool ConfirmFirstKey() => throw new InvalidOperationException("聞かないはず");
    }

    [Fact]
    public async Task Connect_UsesTheInheritedSource_AndTheEntrysUserName()
    {
        using var f = new Flow();
        f.Server.Add("rdp://web-01.example.invalid", @"EXAMPLE\admin", "pw");

        var prep = await f.Connect.PrepareAsync(f.Host, new NoPrompts());
        f.Connect.MarkConnecting(prep.Host);

        Assert.True(prep.IsReady);
        Assert.Equal("pw", prep.Password);
        Assert.Equal(@"EXAMPLE\admin", prep.LogonUserName);
        Assert.Equal(KeePassXc, prep.SessionHost.Source); // ログに書く取り出し元
        Assert.Equal("", ConnectionLogEntry.For(ConnectionEvents.Connecting, prep.SessionHost).UserName ?? ""); // KeePassXC のユーザー名はログに書かない

        // 一覧のホストには書き戻さない
        Assert.Equal("", f.Hosts.Find(f.Host.Id)!.UserName);
        Assert.Null(f.Hosts.Find(f.Host.Id)!.OwnSource);
    }

    [Fact]
    public async Task Connect_KeepsEditsMadeWhileWaiting()
    {
        using var f = new Flow();
        f.Server.Add("rdp://web-01.example.invalid", "admin", "pw");
        var answer = new TaskCompletionSource();
        f.Server.AnswerAfter = answer.Task;

        var preparing = f.Connect.PrepareAsync(f.Host, new NoPrompts());
        var edited = f.Host.Clone();
        edited.DisplayName = "変えた名前";
        f.Hosts.Upsert(edited);
        answer.SetResult();
        f.Connect.MarkConnecting((await preparing).Host);

        Assert.Equal("変えた名前", f.Hosts.Find(f.Host.Id)!.DisplayName);
        Assert.NotNull(f.Hosts.Find(f.Host.Id)!.LastConnected);
    }

    [Fact]
    public async Task Connect_DoesNotBringBackAHostDeletedWhileWaiting()
    {
        using var f = new Flow();
        f.Server.Add("rdp://web-01.example.invalid", "admin", "pw");
        var answer = new TaskCompletionSource();
        f.Server.AnswerAfter = answer.Task;

        var preparing = f.Connect.PrepareAsync(f.Host, new NoPrompts());
        f.Hosts.Remove(f.Host.Id);
        answer.SetResult();
        f.Connect.MarkConnecting((await preparing).Host);

        Assert.Empty(f.Hosts.All);
    }

    /// <summary>閉じたあとに届いた返事で保存しても、ロックした一覧が、暗号化しない形で書かれない。</summary>
    [Fact]
    public async Task SavingAfterDispose_DoesNotWriteThePlainList()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        repo.Upsert(new HostEntry { HostName = "a.example.invalid" });
        repo.SetLock(await HostListLock.CreateAsync(HostListLockKind.MasterPassword, new string('a', 40), null));
        var locked = File.ReadAllText(dir.Paths.HostsFile);
        repo.Dispose();

        repo.SetKeePassXcLink([1, 2, 3]);

        Assert.Equal(locked, File.ReadAllText(dir.Paths.HostsFile));
        Assert.DoesNotContain("a.example.invalid", locked);
    }

    [Fact]
    public async Task Denied_IsLogged_WithoutSecrets()
    {
        using var f = new Flow();
        f.Server.Add("rdp://web-01.example.invalid", "admin", "pw-secret");
        f.Server.AllowAccess = false;

        var prep = await f.Connect.PrepareAsync(f.Host, new NoPrompts());

        Assert.Equal(ConnectPreparationStatus.HelloCancelled, prep.Status);
        Assert.Contains("許可されなかった", prep.StatusText);
        var log = f.LogText();
        Assert.Contains("KeePassXc", log);
        Assert.DoesNotContain("pw-secret", log);
        Assert.All(f.Server.Links.Values, key => Assert.DoesNotContain(key, log));
    }

    [Fact]
    public async Task GlobalSwitch_KeepsTheBuiltInPassword_AndHostSwitchRemovesIt()
    {
        using var f = new Flow();
        await f.Vault.SetPasswordAsync(f.Host.Id, "stored");

        var edited = f.Host.Clone();
        Assert.Null(await f.Editor.ApplyEditAsync(edited, "typed", fromFailedSession: false, () => true));
        Assert.Equal("stored", await f.Vault.GetPasswordAsync(f.Host.Id));

        edited = edited.Clone();
        edited.OwnSource = KeePassXc;
        await f.Editor.ApplyEditAsync(edited, "", fromFailedSession: false, () => true);
        Assert.False(f.Vault.HasPassword(f.Host.Id));

        edited = edited.Clone();
        edited.OwnSource = BuiltIn;
        Assert.True((await f.Editor.ApplyEditAsync(edited, "typed", fromFailedSession: false, () => true))!.Saved);
        Assert.Equal("typed", await f.Vault.GetPasswordAsync(f.Host.Id));
    }

    /// <summary>1.1.0 までのバックアップで上書きしても、ホストだけの保管先は消えない。新しいバックアップなら、そのとおりになる。</summary>
    [Fact]
    public void Import_OldBackup_KeepsTheHostsOwnChoice()
    {
        using var dir = new TempDir();
        using var target = new HostRepository(dir.Paths);
        var host = new HostEntry { HostName = "a.example.invalid", OwnSource = BuiltIn };
        target.Upsert(host);
        var old = new HostEntry { Id = host.Id, HostName = "a.example.invalid" };
        Assert.Null(old.HasOwnSource);

        HostImporter.Apply(target, new HostExportDocument { Hosts = [old] }, ImportConflictMode.Overwrite);
        Assert.Equal(BuiltIn, target.Find(host.Id)!.OwnSource);

        var inherits = new HostEntry { Id = host.Id, HostName = "a.example.invalid", OwnSource = null };
        HostImporter.Apply(target, new HostExportDocument { Hosts = [inherits] }, ImportConflictMode.Overwrite);
        Assert.Null(target.Find(host.Id)!.OwnSource);
    }

    [Fact]
    public void Import_Overwrite_TakesTheGroupsSource()
    {
        using var from = new TempDir();
        using var to = new TempDir();
        using var source = new HostRepository(from.Paths);
        using var target = new HostRepository(to.Paths);
        source.SetGroupSource(source.AddGroup("G").Id, KeePassXc);
        source.SetKeePassXcLink([1, 2, 3]);
        target.AddGroup("G");
        var doc = new HostExportDocument { Groups = [.. source.Groups.Select(g => g.Clone())] };

        HostImporter.Apply(target, doc, ImportConflictMode.Overwrite);

        Assert.Equal(KeePassXc, Assert.Single(target.Groups).Source);
        Assert.Null(target.KeePassXcLink);
    }
}
