using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public sealed class CareerCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fm27yt-careers-" + Guid.NewGuid().ToString("N"));
    private static PlayerRecord Player(long id, int ca) => new() { Uid = id, Name = "球员", Ca = ca };
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public void FileAliasesSurviveRestartAndKeepSeparateCareers()
    {
        var catalog = new CareerCatalog(_root);
        var date = new DateOnly(2026, 8, 1);
        var first = catalog.NewCareer(date);
        catalog.BindFile(first, @"C:\games\Career A.fm");
        catalog.BindFile(first, @"C:\games\Career A copy.fm");
        var second = catalog.OpenFile(@"D:\games\Career A.fm", date);
        var reopened = new CareerCatalog(_root);
        Assert.NotEqual(first, second);
        Assert.Equal(first, reopened.OpenFile("c:/games/career a.fm", date));
        Assert.Equal(first, reopened.OpenFile("c:/games/career a copy.fm", date));
        Assert.Equal(second, reopened.OpenFile("d:/games/career a.fm", date));
        Assert.Throws<ArgumentException>(() => reopened.DirectoryFor("../outside"));
    }

    [Fact]
    public void LoadingAnEarlierSaveForksOnlyPastHistoryAndKeepsOtherAliases()
    {
        var catalog = new CareerCatalog(_root);
        var july = new DateOnly(2026, 7, 1);
        var august = new DateOnly(2026, 8, 1);
        var original = catalog.OpenFile("original.fm", july);
        catalog.BindFile(original, "older.fm");
        var store = new DevelopmentStore(catalog.DirectoryFor(original), "default");
        store.SaveFrame(july, new[] { Player(1, 80) });
        store.SaveFrame(august, new[] { Player(1, 90) });
        store.SaveFavorites(new Dictionary<long, string> { [1] = "球员" });
        catalog.Observe(original, august);

        var branch = catalog.OpenFile("older.fm", july);
        Assert.NotEqual(original, branch);
        var branchStore = new DevelopmentStore(catalog.DirectoryFor(branch), "default");
        Assert.Equal(july, Assert.Single(branchStore.LoadFrames()).Date);
        Assert.Equal("球员", branchStore.LoadFavorites()[1]);
        Assert.Equal(original, catalog.OpenFile("original.fm", august));
        Assert.Equal(branch, new CareerCatalog(_root).OpenFile("older.fm", july));
        Assert.Equal(2, store.LoadFrames().Count);
    }

    [Fact]
    public void CorruptIndexIsNeverReplacedWithAnEmptyOne()
    {
        Directory.CreateDirectory(Path.Combine(_root, "careers"));
        var path = Path.Combine(_root, "careers", "index.json");
        File.WriteAllText(path, "broken");
        Assert.ThrowsAny<Exception>(() => new CareerCatalog(_root));
        Assert.Equal("broken", File.ReadAllText(path));
    }

    [Fact]
    public void LegacyImportCopiesOnlyPastFramesAndCannotBeClaimedByAnotherCareer()
    {
        var july = new DateOnly(2026, 7, 1);
        var august = new DateOnly(2026, 8, 1);
        var legacy = new DevelopmentStore(_root, "default");
        legacy.SaveFrame(july, new[] { Player(1, 80) });
        legacy.SaveFrame(august, new[] { Player(1, 90) });
        legacy.SaveFavorites(new Dictionary<long, string> { [1] = "旧名" });

        var catalog = new CareerCatalog(_root);
        var id = catalog.NewCareer(july);
        var target = new DevelopmentStore(catalog.DirectoryFor(id), "default");
        target.SaveFrame(july, new[] { Player(1, 85) });
        target.SaveFavorites(new Dictionary<long, string> { [1] = "现名", [2] = "另一人" });
        catalog.ImportLegacy(id, "default", july);
        catalog.ImportLegacy(id, "DEFAULT", july);

        var frame = Assert.Single(target.LoadFrames());
        Assert.Equal(july, frame.Date);
        Assert.Equal(85, Assert.Single(frame.Players).Ca);
        Assert.Equal("现名", target.LoadFavorites()[1]);
        Assert.Equal("另一人", target.LoadFavorites()[2]);
        Assert.Equal(2, legacy.LoadFrames().Count);

        var other = new CareerCatalog(_root);
        var otherId = other.NewCareer(august);
        Assert.Throws<InvalidOperationException>(() => other.ImportLegacy(otherId, "default", august));
    }

    [Fact]
    public void SaveAsRebindsNewFileNameToSameCareerAcrossRestart()
    {
        var date = new DateOnly(2026, 8, 1);
        var catalog = new CareerCatalog(_root);
        var id = catalog.OpenFile("save-as-original.fm", date);
        catalog.BindFile(id, @"D:\saves\save-as-copy.fm");
        var reopened = new CareerCatalog(_root);
        Assert.Equal(id, reopened.OpenFile("d:/SAVES/save-as-copy.fm", date));
        Assert.Equal(id, reopened.OpenFile("SAVE-AS-ORIGINAL.FM", date.AddDays(1)));

        reopened.Observe(id, date.AddDays(2));
        reopened.Observe(id, date); // earlier date must not regress latest date (8/3)
        var after = new CareerCatalog(_root);
        Assert.Equal(id, after.OpenFile("save-as-original.fm", date.AddDays(2)));
        Assert.NotEqual(id, after.OpenFile("save-as-original.fm", date.AddDays(1))); // 8/2 < 8/3 still forks
    }

    [Fact]
    public void ImportLegacyWithEmptySourceThrowsWithoutClaimingProfile()
    {
        var catalog = new CareerCatalog(_root);
        var first = catalog.NewCareer(new DateOnly(2026, 8, 1));
        Assert.Throws<InvalidOperationException>(() => catalog.ImportLegacy(first, "empty-legacy", new DateOnly(2026, 8, 1)));

        var second = catalog.NewCareer(new DateOnly(2026, 8, 2));
        Assert.Throws<InvalidOperationException>(() => catalog.ImportLegacy(second, "empty-legacy", new DateOnly(2026, 8, 1)));
        var legacy = new DevelopmentStore(_root, "empty-legacy");
        legacy.SaveFavorites(new Dictionary<long, string> { [9] = "收藏" });
        catalog.ImportLegacy(first, "empty-legacy", new DateOnly(2026, 8, 1));
        Assert.Equal("收藏", new DevelopmentStore(catalog.DirectoryFor(first), "default").LoadFavorites()[9]);
        Assert.Throws<ArgumentException>(() => catalog.ImportLegacy("bad/id", "empty-legacy", new DateOnly(2026, 8, 1)));
    }
}
