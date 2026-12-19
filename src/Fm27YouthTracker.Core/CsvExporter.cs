using System.Globalization;
using System.Text;

namespace Fm27YouthTracker.Core;

public static class CsvExporter
{
    public static readonly string[] SnapshotHeader =
    {
        "snapshot_id", "captured_at", "season", "trigger", "player_uid",
        "name", "age", "position", "ca", "pa",
    };

    public static readonly string[] RosterHeader =
    {
        "player_uid", "name", "birth_date", "first_seen_snapshot", "last_seen_snapshot",
        "last_age", "last_position", "last_ca", "last_pa", "status",
    };

    public static List<SnapshotRow> LoadSnapshots(string path)
    {
        var rows = new List<SnapshotRow>();
        if (!File.Exists(path))
            return rows;

        var first = true;
        foreach (var line in CsvCodec.ReadLines(path))
        {
            if (first)
            {
                first = false;
                if (line.StartsWith("snapshot_id,", StringComparison.Ordinal))
                    continue;
            }

            var f = CsvCodec.ParseLine(line);
            if (f.Count < SnapshotHeader.Length)
                continue;

            rows.Add(new SnapshotRow
            {
                SnapshotId = f[0],
                CapturedAt = f[1],
                Season = f[2],
                Trigger = f[3],
                PlayerUid = long.Parse(f[4], CultureInfo.InvariantCulture),
                Name = f[5],
                Age = int.Parse(f[6], CultureInfo.InvariantCulture),
                Position = f[7],
                Ca = int.Parse(f[8], CultureInfo.InvariantCulture),
                Pa = int.Parse(f[9], CultureInfo.InvariantCulture),
            });
        }

        return rows;
    }

    public static string SerializeSnapshots(IEnumerable<SnapshotRow> rows)
    {
        var sb = new StringBuilder();
        sb.Append(CsvCodec.Join(SnapshotHeader)).Append("\r\n");
        foreach (var r in rows)
        {
            sb.Append(CsvCodec.Join(new[]
            {
                r.SnapshotId, r.CapturedAt, r.Season, r.Trigger,
                r.PlayerUid.ToString(CultureInfo.InvariantCulture),
                r.Name,
                r.Age.ToString(CultureInfo.InvariantCulture),
                r.Position,
                r.Ca.ToString(CultureInfo.InvariantCulture),
                r.Pa.ToString(CultureInfo.InvariantCulture),
            })).Append("\r\n");
        }

        return sb.ToString();
    }

    public static void WriteSnapshots(string path, IEnumerable<SnapshotRow> rows) =>
        AtomicFile.WriteAllText(path, SerializeSnapshots(rows));

    public static List<RosterEntry> LoadRoster(string path)
    {
        var entries = new List<RosterEntry>();
        if (!File.Exists(path))
            return entries;

        var first = true;
        foreach (var line in CsvCodec.ReadLines(path))
        {
            if (first)
            {
                first = false;
                if (line.StartsWith("player_uid,", StringComparison.Ordinal))
                    continue;
            }

            var f = CsvCodec.ParseLine(line);
            if (f.Count < RosterHeader.Length)
                continue;

            entries.Add(new RosterEntry
            {
                PlayerUid = long.Parse(f[0], CultureInfo.InvariantCulture),
                Name = f[1],
                BirthDate = f[2],
                FirstSeenSnapshot = f[3],
                LastSeenSnapshot = f[4],
                LastAge = int.Parse(f[5], CultureInfo.InvariantCulture),
                LastPosition = f[6],
                LastCa = int.Parse(f[7], CultureInfo.InvariantCulture),
                LastPa = int.Parse(f[8], CultureInfo.InvariantCulture),
                Status = f[9],
            });
        }

        return entries;
    }

    public static string SerializeRoster(IEnumerable<RosterEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append(CsvCodec.Join(RosterHeader)).Append("\r\n");
        foreach (var e in entries)
        {
            sb.Append(CsvCodec.Join(new[]
            {
                e.PlayerUid.ToString(CultureInfo.InvariantCulture),
                e.Name,
                e.BirthDate,
                e.FirstSeenSnapshot,
                e.LastSeenSnapshot,
                e.LastAge.ToString(CultureInfo.InvariantCulture),
                e.LastPosition,
                e.LastCa.ToString(CultureInfo.InvariantCulture),
                e.LastPa.ToString(CultureInfo.InvariantCulture),
                e.Status,
            })).Append("\r\n");
        }

        return sb.ToString();
    }

    public static void WriteRoster(string path, IEnumerable<RosterEntry> entries) =>
        AtomicFile.WriteAllText(path, SerializeRoster(entries));
}
