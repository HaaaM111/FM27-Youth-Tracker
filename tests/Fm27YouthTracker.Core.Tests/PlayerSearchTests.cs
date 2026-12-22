using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public sealed class PlayerSearchTests
{
    private static PlayerRecord Player => new()
    {
        Uid = 123456, Name = "林浩然", Position = "AMC", Age = 17, Ca = 0, PredictedCa = 105, Pa = 152,
    };

    [Theory]
    [InlineData("浩然", true)]
    [InlineData("amc", true)]
    [InlineData("2345", true)]
    [InlineData("ST", false)]
    public void MatchesNamePositionOrId(string query, bool expected) =>
        Assert.Equal(expected, new PlayerSearch(query).Matches(Player));

    [Fact]
    public void CombinesPositionAgeAndAbilityFilters()
    {
        var filter = new PlayerSearch(Position: PositionFilter.Midfielder, Age: AgeFilter.Under19, MinCa: 100, MinPa: 140);
        Assert.True(filter.Matches(Player));
        Assert.False((filter with { Age = AgeFilter.Under17 }).Matches(Player));
        Assert.False((filter with { Position = PositionFilter.Attacker }).Matches(Player));
        Assert.False((filter with { MinCa = 120 }).Matches(Player));
        Assert.False((filter with { MinPa = 160 }).Matches(Player));
        Assert.False(filter.Matches(Player with { PredictedCa = 0 }));
    }

    [Theory]
    [InlineData("GK", PositionFilter.Goalkeeper)]
    [InlineData("WBL", PositionFilter.Defender)]
    [InlineData("DM", PositionFilter.Midfielder)]
    [InlineData("AML", PositionFilter.Attacker)]
    [InlineData("", PositionFilter.Any)]
    public void ClassifiesPositions(string position, PositionFilter expected) =>
        Assert.Equal(expected, PlayerSearch.Group(position));
}
