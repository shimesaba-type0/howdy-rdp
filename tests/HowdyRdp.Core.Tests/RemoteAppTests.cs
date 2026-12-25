using System.Text;
using HowdyRdp.Core.Connecting;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.RemoteApps;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.Core.Tests;

/// <summary>アプリだけ接続 (RemoteApp): ホストごとのアプリ、入力の確認、接続先の設定、結果の文、ログ。</summary>
public class RemoteAppTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\cmd.exe", true)]
    [InlineData(@"d:\tools\app.exe", true)]
    [InlineData(@"\\server\share\app.exe", true)]
    [InlineData(@"cmd.exe", false)]
    [InlineData(@"C:cmd.exe", false)]
    [InlineData(@"%SystemRoot%\System32\cmd.exe", false)]
    [InlineData(@"\\\server\app.exe", false)]
    [InlineData(@"||alias", false)]
    public void Absolute_paths_are_drive_or_unc(string path, bool expected) =>
        Assert.Equal(expected, RemoteAppEntry.IsAbsolute(path));

    [Fact]
    public void Validate_accepts_a_normal_app_and_rejects_bad_input()
    {
        Assert.Null(RemoteAppEntry.Validate("イベント ビューアー", @"C:\Windows\System32\mmc.exe", "eventvwr.msc"));
        Assert.Null(RemoteAppEntry.Validate("", @"C:\Program Files\App\app.exe", ""));
        Assert.NotNull(RemoteAppEntry.Validate("名前", "", ""));
        Assert.NotNull(RemoteAppEntry.Validate("名前", "notepad.exe", ""));
        Assert.NotNull(RemoteAppEntry.Validate("名前", "\"C:\\a b\\c.exe\"", ""));
        Assert.NotNull(RemoteAppEntry.Validate("名前", @"C:\a.exe", "x\ny"));
        Assert.NotNull(RemoteAppEntry.Validate(new string('あ', RemoteAppEntry.MaxNameLength + 1), @"C:\a.exe", ""));
        Assert.NotNull(RemoteAppEntry.Validate("名前", @"C:\" + new string('a', RemoteAppEntry.MaxPathLength), ""));
        Assert.NotNull(RemoteAppEntry.Validate("名前", @"C:\a.exe", new string('a', RemoteAppEntry.MaxArgumentsLength + 1)));
    }

    [Fact]
    public void Title_falls_back_to_the_file_name()
    {
        Assert.Equal("mmc.exe", new RemoteAppEntry { Path = @"C:\Windows\System32\mmc.exe" }.Title);
        Assert.Equal("サービス", new RemoteAppEntry { Name = " サービス ", Path = @"C:\Windows\System32\mmc.exe" }.Title);
        Assert.Equal(@"C:\Windows\System32\mmc.exe services.msc", new RemoteAppEntry { Path = @"C:\Windows\System32\mmc.exe", Arguments = "services.msc" }.CommandLine);
    }

    [Fact]
    public void Presets_are_valid_and_copies_get_new_ids()
    {
        Assert.NotEmpty(RemoteAppPresets.All);
        Assert.All(RemoteAppPresets.All, p => Assert.Null(RemoteAppEntry.Validate(p.Name, p.Path, p.Arguments)));
        Assert.DoesNotContain(RemoteAppPresets.All, p => p.Path.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase));

        var preset = RemoteAppPresets.All[0];
        var copy = RemoteAppPresets.Copy(preset);
        Assert.NotEqual(preset.Id, copy.Id);
        Assert.Equal(preset.Path, copy.Path);
    }

    [Fact]
    public void CleanList_drops_empty_entries_fixes_duplicate_ids_and_caps_the_count()
    {
        var same = Guid.NewGuid();
        var apps = new List<RemoteAppEntry?>
        {
            null,
            new() { Id = same, Name = " A ", Path = @" C:\a.exe " },
            new() { Id = same, Name = "B", Path = @"C:\b.exe" },
            new() { Name = "空", Path = "  " },
        };
        apps.AddRange(Enumerable.Range(0, RemoteAppEntry.MaxPerHost + 5).Select(i => new RemoteAppEntry { Path = $@"C:\{i}.exe" }));

        var cleaned = RemoteAppEntry.CleanList(apps);

        Assert.Equal(RemoteAppEntry.MaxPerHost, cleaned.Count);
        Assert.Equal("A", cleaned[0].Name);
        Assert.Equal(@"C:\a.exe", cleaned[0].Path);
        Assert.Equal(same, cleaned[0].Id);
        Assert.NotEqual(same, cleaned[1].Id);
        Assert.Equal(cleaned.Count, cleaned.Select(a => a.Id).Distinct().Count());
        Assert.Empty(RemoteAppEntry.CleanList(null));
    }

    [Fact]
    public void Clone_copies_the_app_list_deeply()
    {
        var host = new HostEntry { HostName = "host.example.invalid", Apps = [new RemoteAppEntry { Name = "A", Path = @"C:\a.exe" }] };

        var copy = host.Clone();
        copy.Apps[0].Name = "変えた";
        copy.Apps.Add(new RemoteAppEntry { Path = @"C:\b.exe" });

        Assert.Single(host.Apps);
        Assert.Equal("A", host.Apps[0].Name);
    }

    [Fact]
    public void Apps_are_saved_and_loaded_with_the_host()
    {
        using var dir = new TempDir();
        var host = new HostEntry
        {
            HostName = "host.example.invalid",
            Apps =
            [
                new RemoteAppEntry { Name = "イベント ビューアー", Path = @"C:\Windows\System32\mmc.exe", Arguments = "eventvwr.msc" },
                new RemoteAppEntry { Name = "空", Path = "" },
            ],
        };
        new HostRepository(dir.Paths).Upsert(host);

        var loaded = new HostRepository(dir.Paths).Find(host.Id)!;

        var app = Assert.Single(loaded.Apps);
        Assert.Equal("イベント ビューアー", app.Name);
        Assert.Equal(@"C:\Windows\System32\mmc.exe", app.Path);
        Assert.Equal("eventvwr.msc", app.Arguments);
        Assert.Equal(host.Apps[0].Id, app.Id);
    }

    [Fact]
    public async Task Apps_go_into_backups_and_come_back()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var host = new HostEntry
        {
            HostName = "host.example.invalid",
            Apps = [new RemoteAppEntry { Name = "サービス", Path = @"C:\Windows\System32\mmc.exe", Arguments = "services.msc" }],
        };
        repo.Upsert(host);

        var path = Path.Combine(dir.Path, "export.json");
        await HostExportFile.WriteAsync(path, HostImporter.CreateExport(repo, null, null), ExportProtection.None);

        var read = HostExportFile.Read(path);
        var app = Assert.Single(Assert.Single(read.Document!.Hosts).Apps);
        Assert.Equal("サービス", app.Name);
        Assert.Equal("services.msc", app.Arguments);
    }

    [Fact]
    public void Sign_out_is_logoff_and_is_recognized()
    {
        var signOut = RemoteAppPresets.SignOut;
        Assert.Null(RemoteAppEntry.Validate(signOut.Name, signOut.Path, signOut.Arguments));
        Assert.EndsWith("logoff.exe", signOut.Path, StringComparison.OrdinalIgnoreCase);
        Assert.True(RemoteAppPresets.IsSignOut(signOut));
        Assert.False(RemoteAppPresets.IsSignOut(RemoteAppPresets.All[0]));
        Assert.DoesNotContain(RemoteAppPresets.All, RemoteAppPresets.IsSignOut);
    }

    [Fact]
    public void Resume_is_rundll32_and_is_recognized()
    {
        var resume = RemoteAppPresets.Resume;
        Assert.Null(RemoteAppEntry.Validate(resume.Name, resume.Path, resume.Arguments));
        Assert.True(RemoteAppPresets.IsResume(resume));
        Assert.False(RemoteAppPresets.IsResume(RemoteAppPresets.SignOut));
        Assert.False(RemoteAppPresets.IsSignOut(resume));
        Assert.False(RemoteAppPresets.IsResume(new RemoteAppEntry { Path = resume.Path, Arguments = "shell32.dll,Control_RunDLL" }));
        Assert.DoesNotContain(RemoteAppPresets.All, RemoteAppPresets.IsResume);
    }

    [Fact]
    public void Hosts_saved_before_this_version_load_with_no_apps()
    {
        using var dir = new TempDir();
        var host = new HostEntry { HostName = "host.example.invalid" };
        new HostRepository(dir.Paths).Upsert(host);

        // 古い hosts.json には apps がない
        var path = dir.Paths.HostsFile;
        var text = File.ReadAllText(path);
        var withoutApps = System.Text.RegularExpressions.Regex.Replace(text, "\"[Aa]pps\"\\s*:\\s*\\[\\s*\\]\\s*,?", "");
        Assert.NotEqual(text, withoutApps);
        Assert.DoesNotMatch("\"[Aa]pps\"", withoutApps);
        File.WriteAllText(path, withoutApps);

        var loaded = new HostRepository(dir.Paths).Find(host.Id)!;
        Assert.NotNull(loaded.Apps);
        Assert.Empty(loaded.Apps);
    }

    [Fact]
    public void Target_setting_turns_off_the_allow_list_and_the_undo_removes_the_value()
    {
        var on = RemoteAppTargetSetting.EnableRegText();
        var off = RemoteAppTargetSetting.DisableRegText();

        Assert.StartsWith("Windows Registry Editor Version 5.00\r\n", on);
        Assert.Contains($"[{RemoteAppTargetSetting.KeyPath}]\r\n\"fDisabledAllowList\"=dword:00000001\r\n", on);
        Assert.Contains($"[{RemoteAppTargetSetting.KeyPath}]\r\n\"fDisabledAllowList\"=-\r\n", off);
        Assert.DoesNotContain("\n", on.Replace("\r\n", ""));
        Assert.DoesNotContain("Applications", on);

        Assert.Equal(@"reg add ""HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList"" /v fDisabledAllowList /t REG_DWORD /d 1 /f", RemoteAppTargetSetting.EnableCommand);
        Assert.Equal(@"reg delete ""HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList"" /v fDisabledAllowList /f", RemoteAppTargetSetting.DisableCommand);
    }

    [Fact]
    public void Reg_files_are_utf16_little_endian_with_bom()
    {
        var bytes = RemoteAppTargetSetting.ToRegFileBytes(RemoteAppTargetSetting.EnableRegText());

        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);
        Assert.Equal(RemoteAppTargetSetting.EnableRegText(), Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2));
    }

    [Fact]
    public void Results_describe_failures_and_point_to_the_target_setting()
    {
        Assert.Null(RemoteAppResults.Describe(RemoteAppResults.Ok));
        Assert.Contains(RemoteAppTargetSetting.EnableFileName, RemoteAppResults.Describe(RemoteAppResults.NotInAllowList));
        Assert.True(RemoteAppResults.NeedsTargetSetting(RemoteAppResults.NotInAllowList));
        Assert.False(RemoteAppResults.NeedsTargetSetting(RemoteAppResults.FileNotFound));
        Assert.Contains("99", RemoteAppResults.Describe(99));
        for (var code = 1; code <= 7; code++)
        {
            Assert.False(string.IsNullOrWhiteSpace(RemoteAppResults.Describe(code)));
        }
    }

    [Fact]
    public void Log_marks_app_only_connections_and_writes_app_names_without_paths()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);
        var sessions = new SessionLog(log);
        var host = new HostEntry { DisplayName = "踏み台", HostName = "host.example.invalid", UserName = "user" };
        var id = Guid.NewGuid();

        sessions.Connecting(host, id, appOnly: true);
        sessions.AppStarted(host, id, "イベント ビューアー");
        sessions.AppFailed(host, id, "サービス", RemoteAppResults.FileNotFound, RemoteAppResults.Describe(RemoteAppResults.FileNotFound)!);

        var rows = Directory.GetFiles(log.Directory).SelectMany(ConnectionLog.Read).ToList();
        Assert.Equal([ConnectionEvents.Connecting, ConnectionEvents.AppStarted, ConnectionEvents.AppFailed], rows.Select(r => r.Event));
        Assert.Equal(SessionLog.AppOnlyMessage, rows[0].Message);
        Assert.Equal("アプリ: イベント ビューアー", rows[1].Message);
        Assert.StartsWith("アプリ: サービス / ", rows[2].Message);
        Assert.Equal(RemoteAppResults.FileNotFound, rows[2].Reason);
        Assert.All(rows, r => Assert.Equal(id, r.ConnectionId));
        Assert.Equal("アプリを開いた", ConnectionLogQuery.EventLabel(ConnectionEvents.AppStarted));
        Assert.Equal("アプリを開けなかった", ConnectionLogQuery.EventLabel(ConnectionEvents.AppFailed));
    }

    [Fact]
    public void Desktop_connections_have_no_app_only_message()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);
        var host = new HostEntry { HostName = "host.example.invalid" };

        new SessionLog(log).Connecting(host, Guid.NewGuid());

        var row = Assert.Single(Directory.GetFiles(log.Directory).SelectMany(ConnectionLog.Read));
        Assert.Null(row.Message);
    }

    [Fact]
    public void Admin_sessions_are_marked_in_the_log()
    {
        using var dir = new TempDir();
        var log = new ConnectionLog(dir.Paths);
        var host = new HostEntry { HostName = "host.example.invalid" };

        new SessionLog(log).Connecting(host, Guid.NewGuid(), admin: true);

        var row = Assert.Single(Directory.GetFiles(log.Directory).SelectMany(ConnectionLog.Read));
        Assert.Equal("管理用セッション", row.Message);
    }
}
