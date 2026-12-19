namespace Fm27YouthTracker.Core;

public static class RosterMerger
{
    public static (List<RosterEntry> Roster, int Added, int Removed) Merge(
        IReadOnlyList<RosterEntry> existing,
        string snapshotId,
        IReadOnlyList<PlayerRecord> current)
    {
        var currentByUid = current.ToDictionary(p => p.Uid);
        var existingByUid = existing.ToDictionary(e => e.PlayerUid);
        var result = new List<RosterEntry>();
        int added = 0, removed = 0;

        foreach (var p in currentByUid.Values.OrderBy(p => p.Uid))
        {
            if (existingByUid.TryGetValue(p.Uid, out var prev))
            {
                var wasDeparted = prev.Status == "departed";
                if (wasDeparted)
                    added++;
                result.Add(prev with
                {
                    Name = p.Name,
                    BirthDate = p.BirthDate,
                    LastSeenSnapshot = snapshotId,
                    LastAge = p.Age,
                    LastPosition = p.Position,
                    LastCa = p.Ca,
                    LastPa = p.Pa,
                    LastPredictedCa = p.PredictedCa,
                    Status = "active",
                });
            }
            else
            {
                added++;
                result.Add(new RosterEntry
                {
                    PlayerUid = p.Uid,
                    Name = p.Name,
                    BirthDate = p.BirthDate,
                    FirstSeenSnapshot = snapshotId,
                    LastSeenSnapshot = snapshotId,
                    LastAge = p.Age,
                    LastPosition = p.Position,
                    LastCa = p.Ca,
                    LastPa = p.Pa,
                    LastPredictedCa = p.PredictedCa,
                    Status = "active",
                });
            }
        }

        foreach (var prev in existing.OrderBy(e => e.PlayerUid))
        {
            if (currentByUid.ContainsKey(prev.PlayerUid))
                continue;

            if (prev.Status == "active")
            {
                removed++;
                result.Add(prev with { Status = "departed" });
            }
            else
            {
                result.Add(prev);
            }
        }

        return (result, added, removed);
    }
}
