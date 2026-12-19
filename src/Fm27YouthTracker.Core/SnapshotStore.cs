namespace Fm27YouthTracker.Core;

public static class SnapshotStore
{
    public const string SnapshotsFileName = "snapshots.csv";
    public const string RosterFileName = "players.csv";
    public const string RankingFileName = "ranking.csv";

    public static string SnapshotsPath(string outputDir) => Path.Combine(outputDir, SnapshotsFileName);
    public static string RosterPath(string outputDir) => Path.Combine(outputDir, RosterFileName);
    public static string RankingsPath(string outputDir) => Path.Combine(outputDir, RankingFileName);

    public static SnapshotMeta? LastSnapshot(string outputDir)
    {
        var rows = CsvExporter.LoadSnapshots(SnapshotsPath(outputDir));
        if (rows.Count == 0)
            return null;
        var last = rows.OrderBy(r => r.SnapshotId, StringComparer.Ordinal).Last();
        return new SnapshotMeta(last.SnapshotId, last.Season);
    }

    public static SnapshotApplyResult Apply(string outputDir, SnapshotInfo info, IReadOnlyList<PlayerRecord> players)
    {
        if (string.IsNullOrWhiteSpace(info.SnapshotId))
            throw new ArgumentException("SnapshotId is required", nameof(info));
        if (players.Count == 0)
            throw new InvalidOperationException("Refusing to apply an empty snapshot");

        var snapshotsPath = SnapshotsPath(outputDir);
        var rosterPath = RosterPath(outputDir);
        var rankingsPath = RankingsPath(outputDir);

        // Only the most recent snapshot is kept: every Apply overwrites the previous snapshot rows.
        var rows = players
            .OrderBy(p => p.Uid)
            .Select(p => new SnapshotRow
            {
                SnapshotId = info.SnapshotId,
                CapturedAt = info.CapturedAtUtc,
                Season = info.Season,
                Trigger = info.Trigger,
                PlayerUid = p.Uid,
                Name = p.Name,
                Age = p.Age,
                Position = p.Position,
                Ca = p.Ca,
                Pa = p.Pa,
                PredictedCa = p.PredictedCa,
            })
            .ToList();
        CsvExporter.WriteSnapshots(snapshotsPath, rows);

        var rankings = YouthRanking.Build(players);
        CsvExporter.WriteRankings(rankingsPath, info.SnapshotId, rankings);

        var existingRoster = CsvExporter.LoadRoster(rosterPath);
        var (roster, added, removed) = RosterMerger.Merge(existingRoster, info.SnapshotId, players);
        CsvExporter.WriteRoster(rosterPath, roster);

        return new SnapshotApplyResult
        {
            WrittenRows = rows.Count,
            TotalSnapshotRows = rows.Count,
            RankingRows = rankings.Count,
            RosterActive = roster.Count(e => e.Status == "active"),
            RosterDeparted = roster.Count(e => e.Status == "departed"),
            RosterAdded = added,
            RosterRemoved = removed,
        };
    }
}
