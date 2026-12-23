namespace Fm27YouthTracker.Core;

public sealed record RankedPlayer
{
    public long PlayerUid { get; init; }
    public string Name { get; init; } = "";
    public int Age { get; init; }
    public string Position { get; init; } = "";
    public int Ca { get; init; }
    public int Pa { get; init; }
    public int CaRank { get; init; }
    public int PaRank { get; init; }
    public int PredictedCa { get; init; }
}

public static class YouthRanking
{
    public static IReadOnlyList<RankedPlayer> Build(IEnumerable<PlayerRecord> players, bool preferPredicted = false)
    {
        var list = players.ToList();
        if (list.Count == 0)
            return Array.Empty<RankedPlayer>();

        var paRanks = ComputeRanks(list, p => p.Pa, p => EffectiveCa(p, preferPredicted));
        var caRanks = ComputeRanks(list, p => EffectiveCa(p, preferPredicted), p => p.Pa);

        return list
            .Select(p => new RankedPlayer
            {
                PlayerUid = p.Uid,
                Name = p.Name,
                Age = p.Age,
                Position = p.Position,
                Ca = p.Ca,
                Pa = p.Pa,
                PredictedCa = p.PredictedCa,
                CaRank = caRanks[p.Uid],
                PaRank = paRanks[p.Uid],
            })
            .OrderBy(r => r.PaRank == 0 ? int.MaxValue : r.PaRank)
            .ThenBy(r => r.CaRank == 0 ? int.MaxValue : r.CaRank)
            .ThenBy(r => r.Name, StringComparer.Ordinal)
            .ThenBy(r => r.PlayerUid)
            .ToList();
    }

    /// <summary>
    /// Predicted CA when preferPredicted is enabled and a prediction exists; otherwise real CA when readable,
    /// falling back to the attribute-based prediction.
    /// </summary>
    public static int EffectiveCa(PlayerRecord p, bool preferPredicted = false)
    {
        if (preferPredicted && p.PredictedCa > 0)
            return p.PredictedCa;
        return p.Ca > 0 ? p.Ca : p.PredictedCa;
    }

    private static Dictionary<long, int> ComputeRanks(
        List<PlayerRecord> players,
        Func<PlayerRecord, int> primary,
        Func<PlayerRecord, int> secondary)
    {
        var ordered = players
            .OrderByDescending(primary)
            .ThenByDescending(secondary)
            .ThenBy(p => p.Age)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ThenBy(p => p.Uid)
            .ToList();

        var ranks = new Dictionary<long, int>(ordered.Count);
        var lastPrimary = 0;
        var lastRank = 0;
        var hasRank = false;
        for (var i = 0; i < ordered.Count; i++)
        {
            var p = ordered[i];
            var value = primary(p);
            if (value <= 0)
            {
                ranks[p.Uid] = 0;
                continue;
            }
            if (!hasRank || value != lastPrimary)
            {
                lastRank = i + 1;
                lastPrimary = value;
                hasRank = true;
            }
            ranks[p.Uid] = lastRank;
        }
        return ranks;
    }
}
