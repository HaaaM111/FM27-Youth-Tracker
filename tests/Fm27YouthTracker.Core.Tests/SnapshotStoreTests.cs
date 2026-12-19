using System.Text;
using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public class SnapshotStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fm27yt-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static PlayerRecord Player(long uid, string name, int age, string pos, int ca, int pa) => new()
    {
        Uid = uid,
        Name = name,
        BirthDate = "2010-01-01",
        Age = age,
        Position = pos,
        Ca = ca,
        Pa = pa,
    };

    private static SnapshotInfo Info(string id, string season, string trigger = "manual") => new()
    {
        SnapshotId = id,
        CapturedAtUtc = "2026-12-19T06:30:00Z",
        Season = season,
        Trigger = trigger,
    };

    [Fact]
    public void Apply_writes_bom_and_roundtrips_snapshot_rows()
    {
        var players = new[]
        {
            Player(200, "张郁", 16, "AMC", 95, 140),
            Player(100, "李,明", 15, "DC", 78, -8),
        };

        var result = SnapshotStore.Apply(_dir, Info("2026-07-01", "2026-27"), players);

        Assert.Equal(2, result.WrittenRows);
        Assert.Equal(2, result.TotalSnapshotRows);
        Assert.Equal(2, result.RosterActive);
        Assert.Equal(2, result.RosterAdded);

        var bytes = File.ReadAllBytes(SnapshotStore.SnapshotsPath(_dir));
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var rows = CsvExporter.LoadSnapshots(SnapshotStore.SnapshotsPath(_dir));
        Assert.Equal(new long[] { 100, 200 }, rows.Select(r => r.PlayerUid).ToArray());
        Assert.Equal("李,明", rows[0].Name);
        Assert.Equal(-8, rows[0].Pa);
        Assert.Equal("AMC", rows[1].Position);
    }

    [Fact]
    public void Apply_overwrites_previous_snapshot_and_ranking_with_latest_only()
    {
        SnapshotStore.Apply(_dir, Info("2026-07-01", "2026-27"), new[] { Player(1, "A", 16, "ST", 90, 120) });
        SnapshotStore.Apply(_dir, Info("2026-08-01", "2026-27", "auto_month"), new[] { Player(1, "A", 16, "ST", 93, 120), Player(2, "B", 15, "GK", 60, 100) });

        var result = SnapshotStore.Apply(_dir, Info("2026-08-01", "2026-27", "manual"), new[] { Player(1, "A", 16, "ST", 94, 120) });

        Assert.Equal(1, result.WrittenRows);
        Assert.Equal(1, result.TotalSnapshotRows);
        Assert.Equal(1, result.RankingRows);
        var rows = CsvExporter.LoadSnapshots(SnapshotStore.SnapshotsPath(_dir));
        var row = Assert.Single(rows);
        Assert.Equal("2026-08-01", row.SnapshotId);
        Assert.Equal(94, row.Ca);

        var rankings = CsvExporter.LoadRankings(SnapshotStore.RankingsPath(_dir));
        var ranked = Assert.Single(rankings);
        Assert.Equal("2026-08-01", ranked.SnapshotId);
        Assert.Equal(1, ranked.PaRank);
        Assert.Equal(1, ranked.CaRank);

        var roster = CsvExporter.LoadRoster(SnapshotStore.RosterPath(_dir));
        Assert.Equal("departed", roster.Single(e => e.PlayerUid == 2).Status);
        Assert.Equal("active", roster.Single(e => e.PlayerUid == 1).Status);
    }

    [Fact]
    public void Apply_writes_pa_ranking_sorted_with_shared_ranks()
    {
        var players = new[]
        {
            Player(1, "A", 17, "ST", 105, 130),
            Player(2, "B", 16, "AMC", 99, 150),
            Player(3, "C", 15, "DC", 88, 130),
            Player(4, "D", 16, "GK", 70, 110),
        };

        var result = SnapshotStore.Apply(_dir, Info("2026-08-01", "2026-27"), players);

        Assert.Equal(4, result.RankingRows);
        var text = File.ReadAllText(SnapshotStore.RankingsPath(_dir), Encoding.UTF8);
        Assert.StartsWith(string.Join(",", CsvExporter.RankingHeader) + "\r\n", text);

        var rankings = CsvExporter.LoadRankings(SnapshotStore.RankingsPath(_dir));
        Assert.Equal(new long[] { 2, 1, 3, 4 }, rankings.Select(r => r.PlayerUid).ToArray());
        Assert.Equal(new[] { 1, 2, 2, 4 }, rankings.Select(r => r.PaRank).ToArray());
        Assert.Equal(new[] { 2, 1, 3, 4 }, rankings.Select(r => r.CaRank).ToArray());
    }

    [Fact]
    public void Roster_tracks_first_seen_last_seen_and_departure()
    {
        SnapshotStore.Apply(_dir, Info("2026-07-01", "2026-27"), new[]
        {
            Player(1, "A", 16, "ST", 90, 120),
            Player(2, "B", 15, "GK", 60, 100),
        });

        var result = SnapshotStore.Apply(_dir, Info("2026-08-01", "2026-27"), new[]
        {
            Player(1, "A", 16, "ST", 95, 120),
            Player(3, "C", 14, "MC", 55, 130),
        });

        Assert.Equal(1, result.RosterAdded);
        Assert.Equal(1, result.RosterRemoved);

        var roster = CsvExporter.LoadRoster(SnapshotStore.RosterPath(_dir));
        var a = roster.Single(e => e.PlayerUid == 1);
        Assert.Equal("2026-07-01", a.FirstSeenSnapshot);
        Assert.Equal("2026-08-01", a.LastSeenSnapshot);
        Assert.Equal(95, a.LastCa);
        Assert.Equal("active", a.Status);

        var b = roster.Single(e => e.PlayerUid == 2);
        Assert.Equal("departed", b.Status);
        Assert.Equal(60, b.LastCa);

        var c = roster.Single(e => e.PlayerUid == 3);
        Assert.Equal("active", c.Status);
        Assert.Equal("2026-08-01", c.FirstSeenSnapshot);
    }

    [Fact]
    public void LastSnapshot_returns_latest_meta_or_null()
    {
        Assert.Null(SnapshotStore.LastSnapshot(_dir));

        SnapshotStore.Apply(_dir, Info("2026-08-01", "2026-27"), new[] { Player(1, "A", 16, "ST", 90, 120) });
        SnapshotStore.Apply(_dir, Info("2026-07-01", "2026-27"), new[] { Player(1, "A", 16, "ST", 88, 120) });

        var last = SnapshotStore.LastSnapshot(_dir);
        Assert.NotNull(last);
        Assert.Equal("2026-07-01", last!.SnapshotId);
        Assert.Equal("2026-27", last.Season);
    }

    [Fact]
    public void Apply_refuses_empty_snapshot_and_leaves_files_untouched()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SnapshotStore.Apply(_dir, Info("2026-07-01", "2026-27"), Array.Empty<PlayerRecord>()));
        Assert.False(File.Exists(SnapshotStore.SnapshotsPath(_dir)));
        Assert.False(File.Exists(SnapshotStore.RosterPath(_dir)));
        Assert.False(File.Exists(SnapshotStore.RankingsPath(_dir)));
    }

    [Fact]
    public void Snapshots_file_uses_crlf_and_expected_header()
    {
        SnapshotStore.Apply(_dir, Info("2026-07-01", "2026-27"), new[] { Player(1, "A", 16, "ST", 90, 120) });
        var text = File.ReadAllText(SnapshotStore.SnapshotsPath(_dir), Encoding.UTF8);
        var expectedHeader = string.Join(",", CsvExporter.SnapshotHeader);
        Assert.StartsWith(expectedHeader + "\r\n", text);
        Assert.DoesNotContain("\n\n", text);
    }
}
