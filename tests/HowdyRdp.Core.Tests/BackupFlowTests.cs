using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

/// <summary>バックアップのエクスポートとインポートの流れ (画面を除いた部分)。</summary>
public class BackupFlowTests
{
    private const string Secret = "example-password-1";

    /// <summary>32 文字以上のパスフレーズ。</summary>
    private const string LongPass = "correct-horse-battery-staple_example-only";

    private sealed class Pc : IDisposable
    {
        private readonly TempDir _dir = new();

        public Pc(FakeKeyProvider? keys = null)
        {
            Keys = keys ?? new FakeKeyProvider();
            Vault = new BuiltInVault(_dir.Paths, Keys);
            Hosts = new HostRepository(_dir.Paths);
            Settings = new SettingsRepository(_dir.Paths);
            Log = new ConnectionLog(_dir.Paths);
            Flow = new BackupFlow(Hosts, Vault, Settings, Log, "test", _ => true);
        }

        public FakeKeyProvider Keys { get; }

        public BuiltInVault Vault { get; }

        public HostRepository Hosts { get; }

        public SettingsRepository Settings { get; }

        public ConnectionLog Log { get; }

        public BackupFlow Flow { get; }

        public string PathOf(string name) => Path.Combine(_dir.Path, name);

        public async Task<HostEntry> AddHostAsync(string? password)
        {
            var host = new HostEntry { DisplayName = "検証用", HostName = "host.example.invalid", UserName = "user" };
            Hosts.Upsert(host);
            if (password is not null)
            {
                await Vault.SetPasswordAsync(host.Id, password);
            }

            return host;
        }

        public void Dispose()
        {
            Hosts.Dispose();
            _dir.Dispose();
        }
    }

    [Fact]
    public void Plain_passwords_only_with_hosts_passwords_and_passphrase()
    {
        Assert.True(new ExportChoices(BackupKind.All, ExportProtection.Passphrase, true, LongPass).PutsPlainPasswords);
        Assert.False(new ExportChoices(BackupKind.All, ExportProtection.Hello, true, null).PutsPlainPasswords);
        Assert.False(new ExportChoices(BackupKind.All, ExportProtection.Passphrase, false, LongPass).PutsPlainPasswords);
        Assert.False(new ExportChoices(BackupKind.Settings, ExportProtection.Passphrase, true, LongPass).PutsPlainPasswords);
    }

    [Fact]
    public async Task Passphrase_backup_moves_hosts_and_passwords_to_another_pc()
    {
        using var a = new Pc();
        var host = await a.AddHostAsync(Secret);
        Assert.Equal(1, a.Flow.SavedPasswordCount);
        var path = a.PathOf("backup.json");

        var exported = await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.All, ExportProtection.Passphrase, true, LongPass));

        Assert.Equal(BackupStatus.Done, exported.Status);
        Assert.Equal("ホスト 1 件とパスワード 1 件と設定をエクスポートしました。", exported.StatusText);
        Assert.DoesNotContain(Secret, File.ReadAllText(path));

        using var b = new Pc();
        await b.Keys.CreateAsync();
        var asked = 0;
        var opened = await b.Flow.OpenAsync(path, () => { asked++; return LongPass; });
        Assert.Equal(BackupOpenStatus.Opened, opened.Status);
        Assert.Equal(1, asked);

        var message = await b.Flow.ApplyAsync(opened.Document!, new ImportChoices(true, ImportConflictMode.Overwrite, false, true));

        Assert.Contains("ホストを 1 件追加", message);
        Assert.Contains("パスワードを 1 件戻しました。", message);
        Assert.Equal(Secret, await b.Vault.GetPasswordAsync(host.Id));
        Assert.Empty(opened.Document!.PasswordsForPassphrase ?? []); // 戻したら中身は消す
    }

    [Fact]
    public async Task Export_hello_cancelled_writes_nothing()
    {
        using var a = new Pc();
        await a.AddHostAsync(Secret);
        a.Keys.CancelNext = true;
        var path = a.PathOf("backup.json");

        var exported = await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Hosts, ExportProtection.Passphrase, true, LongPass));

        Assert.Equal(BackupStatus.HelloCancelled, exported.Status);
        Assert.Equal("本人確認がキャンセルされたので、エクスポートしていません。", exported.StatusText);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Export_to_missing_folder_fails_with_message()
    {
        using var a = new Pc();
        await a.AddHostAsync(null);

        var exported = await a.Flow.ExportAsync(a.PathOf(Path.Combine("no-such-folder", "backup.json")), new ExportChoices(BackupKind.Hosts, ExportProtection.None, false, null));

        Assert.Equal(BackupStatus.Failed, exported.Status);
        Assert.StartsWith("エクスポートできませんでした。", exported.ErrorText);
    }

    [Fact]
    public async Task Settings_only_export_says_settings()
    {
        using var a = new Pc();
        await a.AddHostAsync(Secret);

        var exported = await a.Flow.ExportAsync(a.PathOf("s.json"), new ExportChoices(BackupKind.Settings, ExportProtection.None, true, null));

        Assert.Equal("設定をエクスポートしました。", exported.StatusText);
    }

    [Fact]
    public async Task Open_cancelled_at_passphrase_returns_no_document()
    {
        using var a = new Pc();
        await a.AddHostAsync(null);
        var path = a.PathOf("p.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Hosts, ExportProtection.Passphrase, false, LongPass));

        var opened = await a.Flow.OpenAsync(path, () => null);

        Assert.Equal(BackupOpenStatus.Cancelled, opened.Status);
        Assert.Null(opened.Document);
        Assert.Null(opened.StatusText);
        Assert.Null(opened.ErrorText);
    }

    [Fact]
    public async Task Open_with_wrong_passphrase_cannot_decrypt()
    {
        using var a = new Pc();
        await a.AddHostAsync(null);
        var path = a.PathOf("p.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Hosts, ExportProtection.Passphrase, false, LongPass));

        var opened = await a.Flow.OpenAsync(path, () => LongPass + "-wrong");

        Assert.Equal(BackupOpenStatus.CannotDecrypt, opened.Status);
        Assert.StartsWith("ファイルを開けませんでした。", opened.ErrorText);
    }

    [Fact]
    public async Task Open_hello_file_on_another_pc_cannot_decrypt()
    {
        using var a = new Pc();
        await a.AddHostAsync(Secret);
        var path = a.PathOf("h.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.All, ExportProtection.Hello, true, null));

        using var b = new Pc();
        await b.Keys.CreateAsync();
        var opened = await b.Flow.OpenAsync(path, () => throw new InvalidOperationException("not asked"));

        Assert.Equal(BackupOpenStatus.CannotDecrypt, opened.Status);
    }

    [Fact]
    public async Task Open_broken_file_is_unreadable()
    {
        using var a = new Pc();
        var path = a.PathOf("broken.json");
        File.WriteAllText(path, "{ not json");

        var opened = await a.Flow.OpenAsync(path, () => null);

        Assert.Equal(BackupOpenStatus.Unreadable, opened.Status);
        Assert.StartsWith("ファイルを読めませんでした。", opened.ErrorText);
    }

    [Fact]
    public async Task Restoring_settings_applies_hello_skip_time_right_away()
    {
        using var a = new Pc();
        var settings = a.Settings.Current;
        settings.HelloSkipMinutes = 15;
        a.Settings.Save(settings);
        var path = a.PathOf("s.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Settings, ExportProtection.None, false, null));

        using var b = new Pc();
        var opened = await b.Flow.OpenAsync(path, () => null);
        var message = await b.Flow.ApplyAsync(opened.Document!, new ImportChoices(false, ImportConflictMode.Overwrite, true, false));

        Assert.Contains("設定を戻しました。", message);
        Assert.Equal(15, b.Settings.Current.HelloSkipMinutes);
        Assert.Equal(TimeSpan.FromMinutes(15), b.Vault.SkipDuration);
    }

    [Fact]
    public async Task Restoring_settings_drops_the_remembered_hello()
    {
        using var a = new Pc();
        var host = await a.AddHostAsync(Secret);
        var settings = a.Settings.Current;
        settings.HelloSkipMinutes = 15;
        a.Settings.Save(settings);
        a.Vault.SkipDuration = TimeSpan.FromMinutes(15);
        await a.Vault.GetPasswordAsync(host.Id);
        var signs = a.Keys.SignCount;
        await a.Vault.GetPasswordAsync(host.Id);
        Assert.Equal(signs, a.Keys.SignCount);

        var path = a.PathOf("s.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Settings, ExportProtection.None, false, null));
        var opened = await a.Flow.OpenAsync(path, () => null);
        await a.Flow.ApplyAsync(opened.Document!, new ImportChoices(false, ImportConflictMode.Overwrite, true, false));
        await a.Vault.GetPasswordAsync(host.Id);

        Assert.True(a.Keys.SignCount > signs);
    }

    [Fact]
    public async Task Hello_backup_restores_passwords_on_the_same_pc()
    {
        using var a = new Pc();
        var host = await a.AddHostAsync(Secret);
        var path = a.PathOf("hello.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.All, ExportProtection.Hello, true, null));
        a.Vault.Remove(host.Id);

        var opened = await a.Flow.OpenAsync(path, () => null);
        var message = await a.Flow.ApplyAsync(opened.Document!, new ImportChoices(true, ImportConflictMode.Overwrite, false, true));

        Assert.Contains("パスワードを 1 件戻しました。", message);
        Assert.Equal(Secret, await a.Vault.GetPasswordAsync(host.Id));
    }

    [Fact]
    public async Task Restoring_passwords_hello_cancelled_keeps_hosts_and_says_so()
    {
        using var a = new Pc();
        var host = await a.AddHostAsync(Secret);
        var path = a.PathOf("backup.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Hosts, ExportProtection.Passphrase, true, LongPass));

        using var b = new Pc();
        await b.Keys.CreateAsync();
        var opened = await b.Flow.OpenAsync(path, () => LongPass);
        b.Keys.CancelNext = true;
        var message = await b.Flow.ApplyAsync(opened.Document!, new ImportChoices(true, ImportConflictMode.Overwrite, false, true));

        Assert.Contains("本人確認がキャンセルされたので、パスワードは戻していません。", message);
        Assert.NotNull(b.Hosts.Find(host.Id));
        Assert.False(b.Vault.HasPassword(host.Id));
        Assert.Empty(opened.Document!.PasswordsForPassphrase ?? []);
    }

    [Fact]
    public async Task Discard_clears_plain_passwords()
    {
        using var a = new Pc();
        await a.AddHostAsync(Secret);
        var path = a.PathOf("backup.json");
        await a.Flow.ExportAsync(path, new ExportChoices(BackupKind.Hosts, ExportProtection.Passphrase, true, LongPass));
        var opened = await a.Flow.OpenAsync(path, () => LongPass);
        Assert.NotEmpty(opened.Document!.PasswordsForPassphrase!);

        BackupFlow.Discard(opened.Document!);

        Assert.Empty(opened.Document!.PasswordsForPassphrase!);
    }
}
