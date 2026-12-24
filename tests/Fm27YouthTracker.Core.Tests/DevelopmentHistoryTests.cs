using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public sealed class DevelopmentHistoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fm27yt-development-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    private static PlayerRecord Player(long uid, int ca, int predicted = 0, int pa = 0, bool realPa = false,
        int pace = 10) => new()
    {
        Uid = uid, Name = "球员," + uid, BirthDate = "2010-01-01", Age = 16, Position = "ST",
        Ca = ca, PredictedCa = predicted, Pa = pa, PaIsReal = realPa,
        Attributes = new Dictionary<string, int> { ["Pace"] = pace, ["Finishing"] = 12 },
    };

    [Fact]
    public void FramesRoundTripReplaceSameDateAndKeepOtherDates()
    {
        var store = new DevelopmentStore(_root, "Career_1");
        var july = new DateOnly(2026, 7, 1);
        var august = new DateOnly(2026, 8, 1);
        store.SaveFrame(july, new[] { Player(1, 90, 91, 140, true) });
        store.SaveFrame(august, new[] { Player(1, 92, 93, 141) });
        store.SaveFrame(august, new[] { Player(1, 94, 95, 142, true, 13), Player(2, 70) });

        var frames = store.LoadFrames();
        Assert.Equal(new[] { july, august }, frames.Select(f => f.Date));
        var player = frames[1].Players[0];
        Assert.Equal("球员,1", player.Name);
        Assert.Equal(94, player.Ca);
        Assert.Equal(95, player.PredictedCa);
        Assert.True(player.PaIsReal);
        Assert.Equal(13, player.Attributes["Pace"]);
        Assert.False(frames[1].Players[1].PaIsReal);
    }

    [Fact]
    public void ProfilesAndFavoritesAreIndependent()
    {
        var first = new DevelopmentStore(_root, "Career_A");
        var second = new DevelopmentStore(_root, "Career_B");
        first.SaveFrame(new DateOnly(2026, 1, 1), new[] { Player(1, 90) });
        first.SaveFavorites(new Dictionary<long, string> { [1] = "球员,甲" });

        Assert.Single(new DevelopmentStore(_root, "career_a").LoadFrames());
        Assert.Equal("球员,甲", first.LoadFavorites()[1]);
        Assert.Empty(second.LoadFrames());
        Assert.Empty(second.LoadFavorites());
        first.SaveFavorites(new Dictionary<long, string>());
        Assert.Empty(first.LoadFavorites());
    }

    [Theory]
    [InlineData("")]
    [InlineData("../other")]
    [InlineData("a/b")]
    [InlineData("中文")]
    public void RejectsInvalidProfile(string profile) =>
        Assert.Throws<ArgumentException>(() => new DevelopmentStore(_root, profile));

    [Fact]
    public void RefusesEmptyDuplicateAndCorruptFrames()
    {
        var store = new DevelopmentStore(_root, "default");
        var date = new DateOnly(2026, 1, 1);
        Assert.Throws<ArgumentException>(() => store.SaveFrame(date, Array.Empty<PlayerRecord>()));
        Assert.Throws<ArgumentException>(() => store.SaveFrame(date, new[] { Player(1, 90), Player(1, 91) }));
        store.SaveFrame(date, new[] { Player(1, 90) });
        var path = Path.Combine(_root, "development", "profile-default", "history", "2026-01-01.csv");
        File.WriteAllText(path, "broken");
        Assert.Throws<InvalidDataException>(() => store.LoadFrames());
    }

    [Fact]
    public void RefusesCorruptFavoritesWithoutTreatingThemAsEmpty()
    {
        var store = new DevelopmentStore(_root, "default");
        store.SaveFavorites(new Dictionary<long, string> { [1] = "A" });
        var path = Path.Combine(_root, "development", "profile-default", "favorites.csv");
        File.WriteAllText(path, "player_uid,name\r\ninvalid,A\r\n");
        Assert.Throws<InvalidDataException>(() => store.LoadFavorites());
    }

    [Fact]
    public void GrowthUsesSameSourceAndExcludesNewPlayersAndSameDayFrames()
    {
        var frames = new[]
        {
            new DevelopmentFrame(new DateOnly(2026, 6, 30), new[] { Player(1, 90, 88), Player(2, 0, 70), Player(3, 80) }),
            new DevelopmentFrame(new DateOnly(2026, 7, 12), new[] { Player(1, 95, 93) }),
        };
        var current = new[] { Player(1, 100, 98), Player(2, 75, 77), Player(3, 0, 85), Player(4, 100) };
        var result = DevelopmentHistory.Compare(frames, new DateOnly(2026, 7, 12), current, GrowthPeriod.Month);
        Assert.Equal(new DateOnly(2026, 6, 30), result.BaselineDate);
        Assert.Equal(new long[] { 1, 2 }, result.Rows.Select(r => r.Player.Uid));
        Assert.Equal(AbilityKind.Real, result.Rows[0].Kind);
        Assert.Equal(AbilityKind.Predicted, result.Rows[1].Kind);
        Assert.Equal(7, result.Rows[1].Delta);
    }

    [Fact]
    public void SeasonUsesJulyBoundaryAndFallsBackToFirstAvailableFrame()
    {
        var frames = new[]
        {
            new DevelopmentFrame(new DateOnly(2025, 6, 30), new[] { Player(1, 70) }),
            new DevelopmentFrame(new DateOnly(2025, 7, 1), new[] { Player(1, 75) }),
            new DevelopmentFrame(new DateOnly(2026, 1, 1), new[] { Player(1, 80) }),
        };
        var result = DevelopmentHistory.Compare(frames, new DateOnly(2026, 2, 1), new[] { Player(1, 90) }, GrowthPeriod.Season);
        Assert.Equal(new DateOnly(2025, 6, 30), result.BaselineDate);
        Assert.Equal(20, Assert.Single(result.Rows).Delta);
        var fallback = DevelopmentHistory.Compare(frames.Skip(1).ToArray(), new DateOnly(2026, 2, 1),
            new[] { Player(1, 90) }, GrowthPeriod.Season);
        Assert.Equal(new DateOnly(2025, 7, 1), fallback.BaselineDate);
    }

    [Fact]
    public void PointsRespectWindowAndAttributeChangesRequireCommonValues()
    {
        var frames = new[]
        {
            new DevelopmentFrame(new DateOnly(2025, 1, 1), new[] { Player(1, 70) }),
            new DevelopmentFrame(new DateOnly(2026, 5, 1), new[] { Player(1, 80, pace: 10) }),
            new DevelopmentFrame(new DateOnly(2026, 6, 1), new[] { Player(1, 85, pace: 13) }),
            new DevelopmentFrame(new DateOnly(2026, 8, 1), new[] { Player(1, 90, pace: 15) }),
        };
        var points = DevelopmentHistory.PlayerPoints(frames, 1, new DateOnly(2026, 7, 1), 3);
        Assert.Equal(2, points.Count);
        var change = Assert.Single(DevelopmentHistory.AttributeChanges(points));
        Assert.Equal("Pace", change.Name);
        Assert.Equal(3, change.Delta);
        Assert.Equal(2, DevelopmentHistory.AttributeChanges(points, includeUnchanged: true).Count);
        Assert.Empty(DevelopmentHistory.AttributeChanges(points.Take(1).ToArray()));
    }

    [Fact]
    public void CompareWindowUsesFirstFrameInsideWindowAndPreferPredictedKeepsSourceConsistent()
    {
        var frames = new[]
        {
            new DevelopmentFrame(new DateOnly(2025, 12, 1), new[] { Player(1, 60, 90) }),
            new DevelopmentFrame(new DateOnly(2026, 1, 15), new[] { Player(1, 70, 91) }),
            new DevelopmentFrame(new DateOnly(2026, 4, 1), new[] { Player(1, 80, 92) }),
        };
        var date = new DateOnly(2026, 7, 1);
        var sixMonth = DevelopmentHistory.CompareWindow(frames, Player(1, 90, 100), date, 6);
        Assert.NotNull(sixMonth);
        Assert.Equal(70, sixMonth.Before);
        Assert.Equal(20, sixMonth.Delta);
        Assert.Equal(AbilityKind.Real, sixMonth.Kind);

        var pred = DevelopmentHistory.CompareWindow(frames, Player(1, 90, 100), date, 6, preferPredicted: true);
        Assert.Equal(AbilityKind.Predicted, pred!.Kind);
        Assert.Equal(9, pred.Delta);

        var missing = DevelopmentHistory.CompareWindow(frames, Player(2, 90, 100), date, 6);
        Assert.Null(missing);
        Assert.Null(DevelopmentHistory.ComparePlayer(Player(1, 0, 80), Player(1, 0, 0)));
    }

    [Fact]
    public void PlayerPointsWindowsAndSortOrderAreStable()
    {
        var frames = new[]
        {
            new DevelopmentFrame(new DateOnly(2025, 6, 30), new[] { Player(1, 50) }),
            new DevelopmentFrame(new DateOnly(2025, 7, 1), new[] { Player(1, 60) }),
            new DevelopmentFrame(new DateOnly(2025, 10, 1), new[] { Player(1, 70) }),
            new DevelopmentFrame(new DateOnly(2026, 1, 1), new[] { Player(1, 80) }),
            new DevelopmentFrame(new DateOnly(2026, 1, 2), new[] { Player(1, 81) }),
        };
        var through = new DateOnly(2026, 1, 1);
        Assert.Equal(new[] { 60, 70, 80 }, DevelopmentHistory.PlayerPoints(frames, 1, through, 6).Select(p => p.Player.Ca));
        Assert.Equal(new[] { 70, 80 }, DevelopmentHistory.PlayerPoints(frames, 1, through, 3).Select(p => p.Player.Ca));
        Assert.Equal(new[] { 50, 60, 70, 80 }, DevelopmentHistory.PlayerPoints(frames.Reverse().ToArray(), 1, through, 12).Select(p => p.Player.Ca));

        var change = DevelopmentHistory.AttributeChanges(DevelopmentHistory.PlayerPoints(frames, 1, through, 12));
        Assert.Empty(change);
    }

    [Fact]
    public void AttributeChangesOnlyUseSharedAttributesAndOrderByAbsoluteDelta()
    {
        var p1 = Player(1, 70, pace: 8) with { Attributes = new Dictionary<string, int> { ["Pace"] = 8, ["Passing"] = 14, ["OnlyFirst"] = 5 } };
        var p2 = Player(1, 72, pace: 11) with { Attributes = new Dictionary<string, int> { ["Pace"] = 11, ["Passing"] = 12, ["OnlyLast"] = 19 } };
        var points = new[]
        {
            new DevelopmentPoint(new DateOnly(2026, 1, 1), p1),
            new DevelopmentPoint(new DateOnly(2026, 2, 1), p2),
        };
        var changes = DevelopmentHistory.AttributeChanges(points);
        Assert.Equal(new[] { "Pace", "Passing" }, changes.Select(c => c.Name));
        Assert.Equal(new[] { 3, -2 }, changes.Select(c => c.Delta));
        Assert.Equal(2, DevelopmentHistory.AttributeChanges(points, includeUnchanged: true).Count);
    }

    [Fact]
    public void FrameCacheReusesUnchangedFileAndInvalidatesOnSave()
    {
        var store = new DevelopmentStore(_root, "cachetest");
        var date = new DateOnly(2026, 3, 1);
        store.SaveFrame(date, new[] { Player(1, 80) });
        var first = store.LoadFrames();
        var second = store.LoadFrames();
        Assert.Same(first[0], second[0]);

        store.SaveFrame(date, new[] { Player(1, 95) });
        var third = store.LoadFrames();
        Assert.NotSame(first[0], third[0]);
        Assert.Equal(95, Assert.Single(third[0].Players).Ca);
    }
}
