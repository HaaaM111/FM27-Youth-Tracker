using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public class SnapshotPolicyTests
{
    [Fact]
    public void Auto_snapshot_when_no_previous_snapshot()
    {
        Assert.True(SnapshotPolicy.ShouldAutoSnapshot(
            SnapshotFrequency.Monthly, "2026-27", new DateOnly(2026, 7, 10), null));
    }

    [Fact]
    public void Monthly_skips_within_same_month()
    {
        var last = new SnapshotMeta("2026-07-02", "2026-27");
        Assert.False(SnapshotPolicy.ShouldAutoSnapshot(
            SnapshotFrequency.Monthly, "2026-27", new DateOnly(2026, 7, 30), last));
    }

    [Fact]
    public void Monthly_triggers_in_new_month()
    {
        var last = new SnapshotMeta("2026-07-02", "2026-27");
        Assert.True(SnapshotPolicy.ShouldAutoSnapshot(
            SnapshotFrequency.Monthly, "2026-27", new DateOnly(2026, 8, 1), last));
    }

    [Fact]
    public void Monthly_triggers_in_same_month_different_year()
    {
        var last = new SnapshotMeta("2026-08-01", "2026-27");
        Assert.True(SnapshotPolicy.ShouldAutoSnapshot(
            SnapshotFrequency.Monthly, "2027-28", new DateOnly(2027, 8, 1), last));
    }

    [Theory]
    [InlineData(2026, 7, 1, "2026-27")]
    [InlineData(2026, 12, 31, "2026-27")]
    [InlineData(2027, 6, 30, "2026-27")]
    [InlineData(2027, 7, 1, "2027-28")]
    [InlineData(2029, 8, 15, "2029-30")]
    public void Season_label_starts_in_july(int year, int month, int day, string expected)
    {
        Assert.Equal(expected, SnapshotPolicy.FormatSeason(new DateOnly(year, month, day)));
    }

    [Fact]
    public void Season_only_triggers_on_new_season()
    {
        var last = new SnapshotMeta("2026-08-01", "2026-27");
        Assert.False(SnapshotPolicy.ShouldAutoSnapshot(
            SnapshotFrequency.Season, "2026-27", new DateOnly(2026, 9, 1), last));
        Assert.True(SnapshotPolicy.ShouldAutoSnapshot(
            SnapshotFrequency.Season, "2027-28", new DateOnly(2027, 7, 1), last));
    }
}
