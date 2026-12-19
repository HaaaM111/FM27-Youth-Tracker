namespace Fm27YouthTracker.Core;

public static class SnapshotStore
{
    public const string SnapshotsFileName = "snapshots.csv";
    public const string RosterFileName = "players.csv";

    public static string SnapshotsPath(string outputDir) => Path.Combine(outputDir, SnapshotsFileName);
    public static string RosterPath(string outputDir) => Path.Combine(outputDir, RosterFileName);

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

        var existingSnapshots = CsvExporter.LoadSnapshots(snapshotsPath);
        var newRows = players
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
            })
            .ToList();

        var mergedSnapshots = existingSnapshots
            .Where(r => !string.Equals(r.SnapshotId, info.SnapshotId, StringComparison.Ordinal))
            .Concat(newRows)
            .OrderBy(r => r.SnapshotId, StringComparer.Ordinal)
            .ThenBy(r => r.PlayerUid)
            .ThenBy(r => r.Name, StringComparer.Ordinal)
            .ToList();
        CsvExporter.WriteSnapshots(snapshotsPath, mergedSnapshots);

        var existingRoster = CsvExporter.LoadRoster(rosterPath);
        var (roster, added, removed) = RosterMerger.Merge(existingRoster, info.SnapshotId, players);
        CsvExporter.WriteRoster(rosterPath, roster);

        return new SnapshotApplyResult
        {
            WrittenRows = newRows.Count,
            TotalSnapshotRows = mergedSnapshots.Count,
            RosterActive = roster.Count(e => e.Status == "active"),
            RosterDeparted = roster.Count(e => e.Status == "departed"),
            RosterAdded = added,
            RosterRemoved = removed,
        };
    }
}
