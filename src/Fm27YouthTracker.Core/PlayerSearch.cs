using System.Globalization;

namespace Fm27YouthTracker.Core;

public enum PositionFilter { Any, Goalkeeper, Defender, Midfielder, Attacker }
public enum AgeFilter { Any, Under17, Under19, Age18Plus }

public sealed record PlayerSearch(
    string Query = "", PositionFilter Position = PositionFilter.Any, AgeFilter Age = AgeFilter.Any,
    int MinCa = 0, int MinPa = 0)
{
    public bool Matches(PlayerRecord player, bool preferPredicted = false)
    {
        var query = Query.Trim();
        if (query.Length > 0 &&
            !player.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
            !player.Position.Contains(query, StringComparison.OrdinalIgnoreCase) &&
            !player.Uid.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal))
            return false;
        if (Position != PositionFilter.Any && Group(player.Position) != Position) return false;
        if (Age != AgeFilter.Any && (player.Age <= 0 || Age switch
            {
                AgeFilter.Under17 => player.Age > 16,
                AgeFilter.Under19 => player.Age > 18,
                AgeFilter.Age18Plus => player.Age < 18,
                _ => false,
            })) return false;
        if (MinCa > 0 && YouthRanking.EffectiveCa(player, preferPredicted) < MinCa) return false;
        if (MinPa > 0 && player.Pa < MinPa) return false;
        return true;
    }

    public static PositionFilter Group(string position) => FirstAbbreviation(position) switch
    {
        "GK" => PositionFilter.Goalkeeper,
        "DC" or "SW" or "DL" or "DR" or "WBL" or "WBR" => PositionFilter.Defender,
        "DM" or "MC" or "ML" or "MR" or "AMC" => PositionFilter.Midfielder,
        "AML" or "AMR" or "ST" => PositionFilter.Attacker,
        _ => PositionFilter.Any,
    };

    private static string FirstAbbreviation(string position)
    {
        var text = position.Trim().ToUpperInvariant();
        var split = text.IndexOfAny(new[] { '/', ',', ';', '|', '+', ' ' });
        return split > 0 ? text[..split] : text;
    }

    public static int NextThreshold(int current, params int[] values) =>
        values[(Array.IndexOf(values, current) + 1) % values.Length];
}
