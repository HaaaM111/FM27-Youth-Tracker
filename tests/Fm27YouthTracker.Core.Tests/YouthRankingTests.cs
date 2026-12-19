using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public class YouthRankingTests
{
    private static PlayerRecord Player(long uid, string name, int ca, int pa, int age = 16) => new()
    {
        Uid = uid,
        Name = name,
        Age = age,
        Position = "MC",
        Ca = ca,
        Pa = pa,
    };

    [Fact]
    public void Build_ranks_by_pa_desc_then_ca_and_breaks_ties_deterministically()
    {
        var ranked = YouthRanking.Build(new[]
        {
            Player(3, "C", 100, 140),
            Player(1, "A", 95, 140),
            Player(2, "B", 101, 160),
        });

        Assert.Equal(new long[] { 2, 3, 1 }, ranked.Select(r => r.PlayerUid).ToArray());
        Assert.Equal(new[] { 1, 2, 2 }, ranked.Select(r => r.PaRank).ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, ranked.Select(r => r.CaRank).ToArray());
    }

    [Fact]
    public void Build_marks_missing_ability_ranks_as_zero()
    {
        var ranked = YouthRanking.Build(new[]
        {
            Player(1, "A", 0, 0),
            Player(2, "B", 0, 140),
            Player(3, "C", 0, 160),
        });

        Assert.Equal(new long[] { 3, 2, 1 }, ranked.Select(r => r.PlayerUid).ToArray());
        Assert.Equal(new[] { 1, 2, 0 }, ranked.Select(r => r.PaRank).ToArray());
        Assert.Equal(new[] { 0, 0, 0 }, ranked.Select(r => r.CaRank).ToArray());
    }

    [Fact]
    public void Build_ranks_effective_ca_from_prediction_when_real_ca_missing()
    {
        var ranked = YouthRanking.Build(new[]
        {
            Player(1, "A", 0, 140) with { PredictedCa = 110 },
            Player(2, "B", 0, 140) with { PredictedCa = 130 },
            Player(3, "C", 150, 140) with { PredictedCa = 90 },
        });

        Assert.Equal(new long[] { 3, 2, 1 }, ranked.Select(r => r.PlayerUid).ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, ranked.Select(r => r.CaRank).ToArray());
        Assert.Equal(new[] { 0, 0, 150 }, ranked.OrderBy(r => r.PlayerUid).Select(r => r.Ca).ToArray());
        Assert.Equal(new[] { 110, 130, 90 }, ranked.OrderBy(r => r.PlayerUid).Select(r => r.PredictedCa).ToArray());
    }

    [Fact]
    public void Build_empty_returns_empty()
    {
        Assert.Empty(YouthRanking.Build(Array.Empty<PlayerRecord>()));
    }
}
