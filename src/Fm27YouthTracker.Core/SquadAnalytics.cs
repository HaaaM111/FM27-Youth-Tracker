using System.Globalization;

namespace Fm27YouthTracker.Core;

public sealed record PositionSummary(
    PositionFilter Group,
    string Label,
    int Count,
    double AverageCa,
    double AveragePa,
    int MaxPa,
    string TopPlayerName,
    long TopPlayerUid);

public sealed record AgeBucketSummary(
    string Label,
    AgeFilter Filter,
    int Count,
    double AverageCa,
    double AveragePa);

public sealed record UpsideEntry(
    PlayerRecord Player,
    int EffectiveCa,
    int Pa,
    int Gap,
    double CompletionPercent,
    bool CaIsPredicted,
    bool PaIsReal);

public sealed record SquadSummary(
    int TotalPlayers,
    double AverageAge,
    double AverageCa,
    double AveragePa,
    double AverageGap,
    double AverageCompletionPercent,
    int HighPotentialCount,
    int WonderkidCount,
    int WithRealCaCount,
    int WithPredictedCaCount,
    IReadOnlyList<PositionSummary> Positions,
    IReadOnlyList<AgeBucketSummary> AgeBuckets,
    IReadOnlyList<UpsideEntry> TopUpside);

public static class SquadAnalytics
{
    public const int HighPotentialPaThreshold = 150;
    public const int WonderkidPaThreshold = 170;

    private static readonly (PositionFilter Group, string Label)[] PositionGroups =
    {
        (PositionFilter.Goalkeeper, "门将"),
        (PositionFilter.Defender, "后卫"),
        (PositionFilter.Midfielder, "中场"),
        (PositionFilter.Attacker, "前场"),
    };

    public static SquadSummary Summarize(IEnumerable<PlayerRecord> players, int topUpsideLimit = 8, bool preferPredicted = false)
    {
        var list = players.ToList();
        if (list.Count == 0)
        {
            return new SquadSummary(
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                PositionGroups.Select(g => new PositionSummary(g.Group, g.Label, 0, 0, 0, 0, "", 0)).ToList(),
                BuildAgeBuckets(list, preferPredicted),
                Array.Empty<UpsideEntry>());
        }

        var ages = list.Where(p => p.Age > 0).Select(p => p.Age).ToList();
        var cas = list.Select(p => YouthRanking.EffectiveCa(p, preferPredicted)).Where(v => v > 0).ToList();
        var pas = list.Where(p => p.Pa > 0).Select(p => p.Pa).ToList();

        var upside = list
            .Select(p => BuildUpsideEntry(p, preferPredicted))
            .Where(u => u is not null)
            .Select(u => u!)
            .ToList();

        var positions = PositionGroups
            .Select(g => BuildPositionSummary(g.Group, g.Label, list.Where(p => PlayerSearch.Group(p.Position) == g.Group).ToList(), preferPredicted))
            .ToList();

        var topUpside = upside
            .OrderByDescending(u => u.Gap)
            .ThenByDescending(u => u.Pa)
            .ThenBy(u => u.Player.Age > 0 ? u.Player.Age : int.MaxValue)
            .ThenBy(u => u.Player.Name, StringComparer.Ordinal)
            .ThenBy(u => u.Player.Uid)
            .Take(Math.Max(0, topUpsideLimit))
            .ToList();

        return new SquadSummary(
            TotalPlayers: list.Count,
            AverageAge: ages.Count > 0 ? ages.Average() : 0,
            AverageCa: cas.Count > 0 ? cas.Average() : 0,
            AveragePa: pas.Count > 0 ? pas.Average() : 0,
            AverageGap: upside.Count > 0 ? upside.Average(u => u.Gap) : 0,
            AverageCompletionPercent: upside.Count > 0 ? upside.Average(u => u.CompletionPercent) : 0,
            HighPotentialCount: list.Count(p => p.Pa >= HighPotentialPaThreshold),
            WonderkidCount: list.Count(p => p.Pa >= WonderkidPaThreshold),
            WithRealCaCount: list.Count(p => p.Ca > 0),
            WithPredictedCaCount: list.Count(p => p.Ca <= 0 && p.PredictedCa > 0),
            Positions: positions,
            AgeBuckets: BuildAgeBuckets(list, preferPredicted),
            TopUpside: topUpside);
    }

    public static UpsideEntry? BuildUpsideEntry(PlayerRecord player, bool preferPredicted = false)
    {
        var effectiveCa = YouthRanking.EffectiveCa(player, preferPredicted);
        if (effectiveCa <= 0 || player.Pa <= 0)
            return null;

        var gap = player.Pa - effectiveCa;
        var completion = Math.Clamp(effectiveCa * 100.0 / player.Pa, 0.0, 100.0);
        return new UpsideEntry(
            Player: player,
            EffectiveCa: effectiveCa,
            Pa: player.Pa,
            Gap: gap,
            CompletionPercent: completion,
            CaIsPredicted: preferPredicted ? player.PredictedCa > 0 : player.Ca <= 0 && player.PredictedCa > 0,
            PaIsReal: player.PaIsReal);
    }

    public static string FormatGap(PlayerRecord player, bool preferPredicted = false, bool markEstimated = true)
    {
        var entry = BuildUpsideEntry(player, preferPredicted);
        if (entry is null) return "—";
        var prefix = markEstimated && (entry.CaIsPredicted || !entry.PaIsReal) ? "~" : "";
        var sign = entry.Gap > 0 ? "+" : "";
        return prefix + sign + entry.Gap.ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatCompletion(PlayerRecord player, bool preferPredicted = false)
    {
        var entry = BuildUpsideEntry(player, preferPredicted);
        if (entry is null) return "—";
        return entry.CompletionPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    private static PositionSummary BuildPositionSummary(PositionFilter group, string label, List<PlayerRecord> members, bool preferPredicted)
    {
        if (members.Count == 0)
            return new PositionSummary(group, label, 0, 0, 0, 0, "", 0);

        var cas = members.Select(p => YouthRanking.EffectiveCa(p, preferPredicted)).Where(v => v > 0).ToList();
        var pas = members.Where(p => p.Pa > 0).Select(p => p.Pa).ToList();
        var top = members
            .OrderByDescending(p => p.Pa)
            .ThenByDescending(p => YouthRanking.EffectiveCa(p, preferPredicted))
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ThenBy(p => p.Uid)
            .First();

        return new PositionSummary(
            Group: group,
            Label: label,
            Count: members.Count,
            AverageCa: cas.Count > 0 ? cas.Average() : 0,
            AveragePa: pas.Count > 0 ? pas.Average() : 0,
            MaxPa: top.Pa,
            TopPlayerName: top.Name,
            TopPlayerUid: top.Uid);
    }

    private static IReadOnlyList<AgeBucketSummary> BuildAgeBuckets(List<PlayerRecord> players, bool preferPredicted)
    {
        var buckets = new (string Label, AgeFilter Filter, Func<int, bool> Predicate)[]
        {
            ("≤16 岁", AgeFilter.Under17, age => age is > 0 and <= 16),
            ("17–18 岁", AgeFilter.Under19, age => age is >= 17 and <= 18),
            ("19 岁+", AgeFilter.Age18Plus, age => age >= 19),
        };

        return buckets.Select(bucket =>
        {
            var members = players.Where(p => bucket.Predicate(p.Age)).ToList();
            var cas = members.Select(p => YouthRanking.EffectiveCa(p, preferPredicted)).Where(v => v > 0).ToList();
            var pas = members.Where(p => p.Pa > 0).Select(p => p.Pa).ToList();
            return new AgeBucketSummary(
                Label: bucket.Label,
                Filter: bucket.Filter,
                Count: members.Count,
                AverageCa: cas.Count > 0 ? cas.Average() : 0,
                AveragePa: pas.Count > 0 ? pas.Average() : 0);
        }).ToList();
    }
}
