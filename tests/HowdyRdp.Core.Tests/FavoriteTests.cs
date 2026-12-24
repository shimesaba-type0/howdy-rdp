using HowdyRdp.Core.Models;
using HowdyRdp.Core.Storage;
using HowdyRdp.Core.Transfer;

namespace HowdyRdp.Core.Tests;

/// <summary>お気に入り (Issue #31) の保存と、バックアップからの戻し方。</summary>
public class FavoriteTests
{
    private static HostEntry AddHost(HostRepository repo, bool favorite = false)
    {
        var host = new HostEntry { DisplayName = "web01", HostName = "web01.example.invalid", UserName = "user", Favorite = favorite };
        repo.Upsert(host);
        return host;
    }

    [Fact]
    public void SetFavorite_IsSaved_AndReportsWhetherItChanged()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var host = AddHost(repo);

        Assert.True(repo.SetFavorite(host.Id, true));
        Assert.False(repo.SetFavorite(host.Id, true));
        Assert.False(repo.SetFavorite(Guid.NewGuid(), true));
        Assert.True(new HostRepository(dir.Paths).Find(host.Id)!.Favorite);

        Assert.True(repo.SetFavorite(host.Id, false));
        Assert.False(new HostRepository(dir.Paths).Find(host.Id)!.Favorite);
    }

    [Fact]
    public void Clone_KeepsFavorite()
    {
        Assert.True(new HostEntry { Favorite = true }.Clone().Favorite);
    }

    [Fact]
    public void Import_RestoresFavorites()
    {
        using var from = new TempDir();
        var source = new HostRepository(from.Paths);
        AddHost(source, favorite: true);
        var doc = HostImporter.CreateExport(source, null, "test");

        using var to = new TempDir();
        var target = new HostRepository(to.Paths);
        HostImporter.Apply(target, doc, ImportConflictMode.Overwrite);

        Assert.True(Assert.Single(target.All).Favorite);
    }

    [Fact]
    public void Import_OverwritingWithAFileWithoutFavorites_KeepsTheStar()
    {
        using var dir = new TempDir();
        var repo = new HostRepository(dir.Paths);
        var host = AddHost(repo);
        var doc = HostImporter.CreateExport(repo, null, "test"); // 星を付ける前のファイル
        repo.SetFavorite(host.Id, true);

        HostImporter.Apply(repo, doc, ImportConflictMode.Overwrite);

        Assert.True(Assert.Single(repo.All).Favorite);
    }
}
