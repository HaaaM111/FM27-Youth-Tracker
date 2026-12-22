using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public class SquadAnalyticsTests
{
    [Fact]
    public void Summarize_EmptySquad_ReturnsZeroedStatsAndEmptyBuckets()
    {
        var summary = SquadAnalytics.Summarize(Array.Empty<PlayerRecord>());

        Assert.Equal(0, summary.TotalPlayers);
        Assert.Equal(0, summary.AverageAge);
        Assert.Equal(0, summary.AverageCa);
        Assert.Equal(0, summary.AveragePa);
        Assert.Equal(0, summary.AverageGap);
        Assert.Equal(0, summary.AverageCompletionPercent);
        Assert.Equal(0, summary.HighPotentialCount);
        Assert.Equal(0, summary.WonderkidCount);
        Assert.Equal(4, summary.Positions.Count);
        Assert.All(summary.Positions, p => Assert.Equal(0, p.Count));
        Assert.Equal(3, summary.AgeBuckets.Count);
        Assert.All(summary.AgeBuckets, b => Assert.Equal(0, b.Count));
        Assert.Empty(summary.TopUpside);
    }

    [Fact]
    public void Summarize_MixedRealAndPredictedCa_ComputesAveragesAndCounts()
    {
        var players = new[]
        {
            new PlayerRecord { Uid = 1, Name = "Keeper", Age = 16, Position = "GK", Ca = 80, Pa = 160, PaIsReal = true },
            new PlayerRecord { Uid = 2, Name = "CenterBack", Age = 18, Position = "DC", Ca = 0, PredictedCa = 100, Pa = 175, PaIsReal = false },
            new PlayerRecord { Uid = 3, Name = "Striker", Age = 20, Position = "ST", Ca = 120, Pa = 140, PaIsReal = true },
            new PlayerRecord { Uid = 4, Name = "NoData", Age = 17, Position = "MC", Ca = 0, PredictedCa = 0, Pa = 0 },
        };

        var summary = SquadAnalytics.Summarize(players, topUpsideLimit: 2);

        Assert.Equal(4, summary.TotalPlayers);
        Assert.Equal(17.75, summary.AverageAge, 2);
        Assert.Equal(100.0, summary.AverageCa, 2);
        Assert.Equal((160 + 175 + 140) / 3.0, summary.AveragePa, 2);
        Assert.Equal(2, summary.HighPotentialCount);
        Assert.Equal(1, summary.WonderkidCount);
        Assert.Equal(2, summary.WithRealCaCount);
        Assert.Equal(1, summary.WithPredictedCaCount);

        // Upside gaps: Keeper=80, CenterBack=75, Striker=20
        Assert.Equal((80 + 75 + 20) / 3.0, summary.AverageGap, 2);
        Assert.Equal(2, summary.TopUpside.Count);
        Assert.Equal(1, summary.TopUpside[0].Player.Uid);
        Assert.Equal(80, summary.TopUpside[0].Gap);
        Assert.Equal(50.0, summary.TopUpside[0].CompletionPercent, 2);
        Assert.False(summary.TopUpside[0].CaIsPredicted);
        Assert.Equal(2, summary.TopUpside[1].Player.Uid);
        Assert.Equal(75, summary.TopUpside[1].Gap);
        Assert.True(summary.TopUpside[1].CaIsPredicted);
        Assert.False(summary.TopUpside[1].PaIsReal);

        var gk = summary.Positions.Single(p => p.Group == PositionFilter.Goalkeeper);
        Assert.Equal(1, gk.Count);
        Assert.Equal(160, gk.MaxPa);
        Assert.Equal("Keeper", gk.TopPlayerName);

        var mid = summary.Positions.Single(p => p.Group == PositionFilter.Midfielder);
        Assert.Equal(1, mid.Count);
        Assert.Equal(0, mid.AverageCa);
        Assert.Equal(0, mid.AveragePa);

        Assert.Equal(1, summary.AgeBuckets[0].Count); // <=16
        Assert.Equal(2, summary.AgeBuckets[1].Count); // 17-18
        Assert.Equal(1, summary.AgeBuckets[2].Count); // 19+
    }

    [Fact]
    public void BuildUpsideEntry_ClampsCompletionWhenCaExceedsPa()
    {
        var player = new PlayerRecord { Uid = 10, Name = "Maxed", Age = 20, Position = "MC", Ca = 135, Pa = 130, PaIsReal = true };
        var entry = SquadAnalytics.BuildUpsideEntry(player);

        Assert.NotNull(entry);
        Assert.Equal(-5, entry!.Gap);
        Assert.Equal(100.0, entry.CompletionPercent, 2);
        Assert.Equal("-5", SquadAnalytics.FormatGap(player));
        Assert.Equal("100%", SquadAnalytics.FormatCompletion(player));
    }

    [Fact]
    public void FormatGapAndCompletion_ReturnDashWhenMissingData()
    {
        var player = new PlayerRecord { Uid = 11, Name = "Unknown", Age = 16, Position = "ST", Ca = 0, PredictedCa = 0, Pa = 150 };
        Assert.Equal("—", SquadAnalytics.FormatGap(player));
        Assert.Equal("—", SquadAnalytics.FormatCompletion(player));
    }
}
