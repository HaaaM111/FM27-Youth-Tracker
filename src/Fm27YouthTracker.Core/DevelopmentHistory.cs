namespace Fm27YouthTracker.Core;

public enum GrowthPeriod
{
    Month,
    Season,
}

public enum AbilityKind
{
    Real,
    Predicted,
    Perceived,
}

public sealed record DevelopmentFrame(DateOnly Date, IReadOnlyList<PlayerRecord> Players);
public sealed record DevelopmentPoint(DateOnly Date, PlayerRecord Player);
public sealed record GrowthRow(PlayerRecord Player, int Before, int After, AbilityKind Kind)
{
    public int Delta => After - Before;
}
public sealed record GrowthResult(DateOnly? BaselineDate, DateOnly CurrentDate, IReadOnlyList<GrowthRow> Rows);
public sealed record AttributeChange(string Name, int Before, int After)
{
    public int Delta => After - Before;
}

public static class DevelopmentHistory
{
    public static GrowthResult Compare(
        IReadOnlyList<DevelopmentFrame> frames, DateOnly currentDate,
        IReadOnlyList<PlayerRecord> currentPlayers, GrowthPeriod period, bool preferPredicted = false)
    {
        var start = period == GrowthPeriod.Month
            ? new DateOnly(currentDate.Year, currentDate.Month, 1)
            : new DateOnly(currentDate.Month >= 7 ? currentDate.Year : currentDate.Year - 1, 7, 1);
        var earlier = frames.Where(f => f.Date < currentDate).OrderBy(f => f.Date).ToList();
        var baseline = earlier.LastOrDefault(f => f.Date < start) ?? earlier.FirstOrDefault();
        if (baseline is null)
            return new GrowthResult(null, currentDate, Array.Empty<GrowthRow>());

        var previous = baseline.Players.ToDictionary(p => p.Uid);
        var rows = new List<GrowthRow>();
        foreach (var player in currentPlayers)
        {
            if (!previous.TryGetValue(player.Uid, out var before))
                continue;
            if (ComparePlayer(before, player, preferPredicted) is { } row) rows.Add(row);
        }

        return new GrowthResult(baseline.Date, currentDate, rows
            .OrderByDescending(r => r.Delta)
            .ThenBy(r => r.Player.Name, StringComparer.Ordinal)
            .ThenBy(r => r.Player.Uid).ToList());
    }

    public static GrowthRow? ComparePlayer(PlayerRecord before, PlayerRecord current, bool preferPredicted = false)
    {
        // Never compare a real CA with an estimate. Both sides must use the same source.
        if (preferPredicted && before.PredictedCa > 0 && current.PredictedCa > 0)
            return new GrowthRow(current, before.PredictedCa, current.PredictedCa, AbilityKind.Predicted);
        if (before.Ca > 0 && current.Ca > 0)
            return new GrowthRow(current, before.Ca, current.Ca, AbilityKind.Real);
        if (before.PredictedCa > 0 && current.PredictedCa > 0)
            return new GrowthRow(current, before.PredictedCa, current.PredictedCa, AbilityKind.Predicted);
        return null;
    }

    public static GrowthRow? CompareWindow(
        IReadOnlyList<DevelopmentFrame> frames, PlayerRecord current, DateOnly date, int months, bool preferPredicted = false)
    {
        var start = date.AddMonths(-months);
        var earlier = frames.Where(f => f.Date < date).OrderBy(f => f.Date).ToList();
        var baseline = earlier.FirstOrDefault(f => f.Date >= start);
        var before = baseline?.Players.FirstOrDefault(p => p.Uid == current.Uid);
        return before is null ? null : ComparePlayer(before, current, preferPredicted);
    }

    public static IReadOnlyList<DevelopmentPoint> PlayerPoints(
        IReadOnlyList<DevelopmentFrame> frames, long uid, DateOnly through, int months)
    {
        var start = through.AddMonths(-months);
        var points = new List<DevelopmentPoint>();
        foreach (var frame in frames.Where(f => f.Date >= start && f.Date <= through).OrderBy(f => f.Date))
        {
            var player = frame.Players.FirstOrDefault(p => p.Uid == uid);
            if (player is not null)
                points.Add(new DevelopmentPoint(frame.Date, player));
        }
        return points;
    }

    public static IReadOnlyList<AttributeChange> AttributeChanges(
        IReadOnlyList<DevelopmentPoint> points, bool includeUnchanged = false)
    {
        if (points.Count < 2)
            return Array.Empty<AttributeChange>();
        var first = points[0].Player.Attributes;
        var last = points[^1].Player.Attributes;
        return first.Where(pair => last.TryGetValue(pair.Key, out var value) && (includeUnchanged || value != pair.Value))
            .Select(pair => new AttributeChange(pair.Key, pair.Value, last[pair.Key]))
            .OrderByDescending(c => Math.Abs(c.Delta))
            .ThenBy(c => c.Name, StringComparer.Ordinal).ToList();
    }
}
