using System.Text.Json;
using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;

namespace HowdyRdp.Core.Tests;

/// <summary>
/// v1.0.2 の形の hosts.json と settings.json を、そのまま開けること。
/// 書いてあった値が、開いて保存し直しても 1 つも変わらないことを見る (項目が増えるのはよい)。
/// </summary>
public class OpenV102FilesTests
{
    private const string Hosts = """
        {
          "Version": 2,
          "Groups": [
            { "Id": "11111111-1111-1111-1111-111111111111", "Name": "本社", "Color": "#2563EB", "ParentId": null, "Collapsed": false },
            { "Id": "22222222-2222-2222-2222-222222222222", "Name": "検証", "Color": null, "ParentId": "11111111-1111-1111-1111-111111111111", "Collapsed": true }
          ],
          "Hosts": [
            {
              "Id": "33333333-3333-3333-3333-333333333333",
              "DisplayName": "web01",
              "HostName": "web01.example.invalid",
              "Port": 3390,
              "UserName": "EXAMPLE\\user",
              "Source": "BuiltIn",
              "LastConnected": "2026-12-14T09:30:00+09:00",
              "GroupId": "22222222-2222-2222-2222-222222222222",
              "Color": "#DC2626",
              "Tags": [ "本番", "AD" ],
              "Notes": "1 行目\r\n2 行目",
              "Rdp": {
                "DesktopWidth": 1280,
                "DesktopHeight": 800,
                "ColorDepth": 16,
                "AudioMode": "DoNotPlay",
                "AudioCapture": true,
                "KeyboardMode": "RemoteComputer",
                "RedirectClipboard": false,
                "RedirectPrinters": false,
                "RedirectDrives": true,
                "RedirectSmartCards": false,
                "ConnectionType": "Lan",
                "BitmapCache": false,
                "AutoReconnect": false
              }
            },
            {
              "Id": "44444444-4444-4444-4444-444444444444",
              "DisplayName": "",
              "HostName": "192.0.2.10",
              "Port": 3389,
              "UserName": "",
              "Source": "BuiltIn",
              "LastConnected": null,
              "GroupId": null,
              "Color": null,
              "Tags": [],
              "Notes": "",
              "Rdp": null
            }
          ],
          "TagColors": [ { "Name": "本番", "Color": "#DC2626" } ]
        }
        """;

    private const string Settings = """
        {
          "HelloSkipMinutes": 5,
          "DefaultRdp": {
            "DesktopWidth": 1280,
            "DesktopHeight": 800,
            "ColorDepth": 16,
            "AudioMode": "RemoteComputer",
            "AudioCapture": true,
            "KeyboardMode": "ThisComputer",
            "RedirectClipboard": false,
            "RedirectPrinters": false,
            "RedirectDrives": true,
            "RedirectSmartCards": false,
            "ConnectionType": "Wan",
            "BitmapCache": false,
            "AutoReconnect": false
          },
          "Log": { "Enabled": false, "Directory": "D:\\logs", "FileNameFormat": "log-%Y-%m.jsonl" },
          "PreferHelloAtUnlock": true,
          "MainWindow": { "X": 10, "Y": 20, "Width": 1200, "Height": 700, "Maximized": true },
          "MainList": { "NameWidth": 210, "TagsWidth": 170, "AddressWidth": 180, "DetailWidth": 400 }
        }
        """;

    [Fact]
    public void Hosts_KeepEveryValue_AndUseTheDefaultsAsBefore()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Paths.HostsFile, Hosts);

        var repo = new HostRepository(dir.Paths);
        repo.Save();

        AssertKept(Hosts, File.ReadAllText(dir.Paths.HostsFile));

        var plain = repo.Find(Guid.Parse("44444444-4444-4444-4444-444444444444"))!;
        Assert.Empty(plain.Apps);
        Assert.False(plain.Favorite);
        Assert.All(repo.Groups, g => Assert.Null(g.Rdp));

        // 自分の設定を持たないホストは、v1.0.2 と同じく全体の既定値を使う
        Assert.Equal(RdpSourceKind.Defaults, repo.RdpSourceOf(plain).Kind);
    }

    [Fact]
    public void Settings_KeepEveryValue()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Paths.SettingsFile, Settings);

        var repo = new SettingsRepository(dir.Paths);
        repo.Save(repo.Current);

        AssertKept(Settings, File.ReadAllText(dir.Paths.SettingsFile));
        Assert.Equal(GlassMode.Bands, repo.Current.MainGlass);
        Assert.Equal(HotKey.DefaultText, repo.Current.CommandKeyInUse);
        Assert.True(repo.Current.SessionTree.Open);
    }

    private static void AssertKept(string before, string after)
    {
        using var old = JsonDocument.Parse(before);
        using var now = JsonDocument.Parse(after);
        AssertKept(old.RootElement, now.RootElement, "$");
    }

    /// <summary>前の JSON にある値が、全部そのまま残っているか。</summary>
    private static void AssertKept(JsonElement before, JsonElement after, string path)
    {
        Assert.True(before.ValueKind == after.ValueKind, $"{path}: {before.ValueKind} が {after.ValueKind} になった");
        switch (before.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in before.EnumerateObject())
                {
                    Assert.True(after.TryGetProperty(p.Name, out var value), $"{path}.{p.Name} がなくなった");
                    AssertKept(p.Value, value, $"{path}.{p.Name}");
                }

                break;
            case JsonValueKind.Array:
                Assert.True(before.GetArrayLength() == after.GetArrayLength(), $"{path}: 件数が変わった");
                for (var i = 0; i < before.GetArrayLength(); i++)
                {
                    AssertKept(before[i], after[i], $"{path}[{i}]");
                }

                break;
            default:
                Assert.True(before.ToString() == after.ToString(), $"{path}: {before} が {after} になった");
                break;
        }
    }
}
