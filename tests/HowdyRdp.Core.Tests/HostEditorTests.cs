using HowdyRdp.Core.Connecting;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Vault;

namespace HowdyRdp.Core.Tests;

/// <summary>ホストの追加・編集・削除と、そのときのパスワードの保存。</summary>
public class HostEditorTests
{
    private sealed class Setup : IDisposable
    {
        private readonly TempDir _dir = new();

        public Setup()
        {
            Keys = new FakeKeyProvider();
            Vault = new BuiltInVault(_dir.Paths, Keys) { SkipDuration = TimeSpan.FromMinutes(5) };
            Hosts = new HostRepository(_dir.Paths);
            Log = new ConnectionLog(_dir.Paths);
            Editor = new HostEditor(Hosts, Vault, Log);
        }

        public FakeKeyProvider Keys { get; }

        public BuiltInVault Vault { get; }

        public HostRepository Hosts { get; }

        public ConnectionLog Log { get; }

        public HostEditor Editor { get; }

        public int FirstKeyCount { get; private set; }

        public bool FirstKeyOk { get; set; } = true;

        public bool ConfirmFirstKey()
        {
            FirstKeyCount++;
            return FirstKeyOk;
        }

        public static HostEntry NewHost() => new() { DisplayName = "web-01", HostName = "web-01.example.invalid", UserName = "admin" };

        public IReadOnlyList<ConnectionLogEntry> LogRows()
        {
            var files = Directory.Exists(Log.Directory) ? Directory.GetFiles(Log.Directory) : [];
            return files.SelectMany(ConnectionLog.Read).ToList();
        }

        public void Dispose()
        {
            Hosts.Dispose();
            _dir.Dispose();
        }
    }

    [Fact]
    public async Task Add_without_password_saves_host_only()
    {
        using var s = new Setup();
        var host = Setup.NewHost();

        var save = await s.Editor.AddAsync(host, "", s.ConfirmFirstKey);

        Assert.Null(save);
        Assert.NotNull(s.Hosts.Find(host.Id));
        Assert.False(s.Vault.HasPassword(host.Id));
        Assert.Equal(0, s.FirstKeyCount);
        Assert.Equal(0, s.Keys.SignCount);
    }

    [Fact]
    public async Task Add_first_password_explains_the_key_then_saves_with_hello()
    {
        using var s = new Setup();
        var host = Setup.NewHost();

        var save = await s.Editor.AddAsync(host, "p@ss", s.ConfirmFirstKey);

        Assert.Equal(VaultSaveStatus.Saved, save!.Status);
        Assert.Equal(1, s.FirstKeyCount);
        Assert.Equal(1, s.Keys.CreateCount);
        Assert.True(s.Vault.HasPassword(host.Id));
        Assert.Equal("パスワードを暗号化して保存しました。", save.StatusText);
    }

    [Fact]
    public async Task Add_declined_at_first_key_keeps_host_without_key()
    {
        using var s = new Setup();
        s.FirstKeyOk = false;
        var host = Setup.NewHost();

        var save = await s.Editor.AddAsync(host, "p@ss", s.ConfirmFirstKey);

        Assert.Equal(VaultSaveStatus.Declined, save!.Status);
        Assert.Null(save.StatusText);
        Assert.NotNull(s.Hosts.Find(host.Id));
        Assert.False(s.Vault.IsInitialized);
        Assert.Equal(0, s.Keys.CreateCount);
    }

    [Fact]
    public async Task Add_hello_cancelled_keeps_host_and_says_not_saved()
    {
        using var s = new Setup();
        await s.Keys.CreateAsync();
        s.Keys.CancelNext = true;
        var host = Setup.NewHost();

        var save = await s.Editor.AddAsync(host, "p@ss", s.ConfirmFirstKey);

        Assert.Equal(VaultSaveStatus.Cancelled, save!.Status);
        Assert.Equal("本人確認がキャンセルされたので、保存していません。", save.StatusText);
        Assert.NotNull(s.Hosts.Find(host.Id));
        Assert.False(s.Vault.HasPassword(host.Id));
    }

    [Fact]
    public async Task Edit_password_asks_hello_even_inside_skip_time()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "old", s.ConfirmFirstKey);
        Assert.Equal("old", await s.Vault.GetPasswordAsync(host.Id)); // 取り出しで省略時間が始まる
        var signs = s.Keys.SignCount;

        var save = await s.Editor.ApplyEditAsync(host, "new", fromFailedSession: false, s.ConfirmFirstKey);

        Assert.Equal(VaultSaveStatus.Saved, save!.Status);
        Assert.True(s.Keys.SignCount > signs);
        Assert.Equal("new", await s.Vault.GetPasswordAsync(host.Id));
    }

    [Fact]
    public async Task Edit_without_new_password_keeps_saved_password_and_asks_nothing()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "keep", s.ConfirmFirstKey);
        var signs = s.Keys.SignCount;
        host.DisplayName = "web-01 (renamed)";

        var save = await s.Editor.ApplyEditAsync(host, "", fromFailedSession: true, s.ConfirmFirstKey);

        Assert.Null(save);
        Assert.Equal(signs, s.Keys.SignCount);
        Assert.Equal("web-01 (renamed)", s.Hosts.Find(host.Id)!.DisplayName);
        Assert.True(s.Vault.HasPassword(host.Id));
        Assert.Empty(s.LogRows());
    }

    [Fact]
    public async Task Edit_moving_off_builtin_removes_saved_password_and_ignores_password_box()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "p@ss", s.ConfirmFirstKey);
        var signs = s.Keys.SignCount;
        host.Source = CredentialSourceKind.KeePassXc;

        var save = await s.Editor.ApplyEditAsync(host, "typed-before-switch", fromFailedSession: true, s.ConfirmFirstKey);

        Assert.Null(save);
        Assert.False(s.Vault.HasPassword(host.Id));
        Assert.Equal(signs, s.Keys.SignCount);
        Assert.Equal(CredentialSourceKind.KeePassXc, s.Hosts.Find(host.Id)!.Source);
        Assert.Empty(s.LogRows());
    }

    [Fact]
    public async Task Edit_from_failed_session_logs_reentered_and_saved()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "wrong", s.ConfirmFirstKey);

        await s.Editor.ApplyEditAsync(host, "right", fromFailedSession: true, s.ConfirmFirstKey);

        var row = Assert.Single(s.LogRows());
        Assert.Equal(ConnectionEvents.PasswordReentered, row.Event);
        Assert.Equal(HostEditor.ReenteredSavedMessage, row.Message);
        Assert.Equal(host.Id, row.HostId);
        Assert.DoesNotContain("right", System.Text.Json.JsonSerializer.Serialize(row));
    }

    [Fact]
    public async Task Edit_from_failed_session_hello_cancelled_logs_not_saved()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "wrong", s.ConfirmFirstKey);
        s.Keys.CancelNext = true;

        var save = await s.Editor.ApplyEditAsync(host, "right", fromFailedSession: true, s.ConfirmFirstKey);

        Assert.Equal(VaultSaveStatus.Cancelled, save!.Status);
        var row = Assert.Single(s.LogRows());
        Assert.Equal(HostEditor.ReenteredNotSavedMessage, row.Message);
        Assert.Equal("wrong", await s.Vault.GetPasswordAsync(host.Id));
    }

    [Fact]
    public async Task Edit_from_failed_session_declined_at_first_key_logs_not_saved()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "", s.ConfirmFirstKey);
        s.FirstKeyOk = false;

        var save = await s.Editor.ApplyEditAsync(host, "right", fromFailedSession: true, s.ConfirmFirstKey);

        Assert.Equal(VaultSaveStatus.Declined, save!.Status);
        var row = Assert.Single(s.LogRows());
        Assert.Equal(HostEditor.ReenteredNotSavedMessage, row.Message);
        Assert.False(s.Vault.IsInitialized);
    }

    [Fact]
    public async Task Edit_from_host_list_writes_no_log()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "old", s.ConfirmFirstKey);

        await s.Editor.ApplyEditAsync(host, "new", fromFailedSession: false, s.ConfirmFirstKey);

        Assert.Empty(s.LogRows());
    }

    [Fact]
    public async Task Delete_removes_host_and_saved_password()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "p@ss", s.ConfirmFirstKey);

        s.Editor.Delete(host.Id);

        Assert.Null(s.Hosts.Find(host.Id));
        Assert.False(s.Vault.HasPassword(host.Id));
    }

    [Fact]
    public async Task Current_returns_saved_host()
    {
        using var s = new Setup();
        var host = Setup.NewHost();
        await s.Editor.AddAsync(host, "", s.ConfirmFirstKey);
        var stale = new HostEntry { Id = host.Id, DisplayName = "stale" };

        Assert.Equal("web-01", s.Editor.Current(stale).DisplayName);
        Assert.True(s.Editor.HasPassword(host.Id) == s.Vault.HasPassword(host.Id));
    }
}
