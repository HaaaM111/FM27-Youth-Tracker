namespace Fm27YouthTracker.Core;

/// <summary>
/// Estimates current ability from visible attributes with a community CA-weight table
/// (per position group). The result is an approximation for reference only, not the hidden game CA.
/// Attributes that do not contribute to CA (aggression, determination, flair, natural fitness,
/// hidden attributes, weak foot) are intentionally excluded.
/// </summary>
public static class CaPredictor
{
    public const int MinScore = 1;
    public const int MaxScore = 200;
    private const double MinWeightCoverage = 0.7;
    private const int MinAttributeCount = 8;

    private static readonly Dictionary<string, int> GkWeights = new(StringComparer.Ordinal)
    {
        ["Reflexes"] = 15, ["Handling"] = 15,
        ["AerialReach"] = 10, ["CommandOfArea"] = 10, ["Communication"] = 10, ["Kicking"] = 10,
        ["OneOnOnes"] = 10, ["Bravery"] = 10, ["Decisions"] = 10, ["Positioning"] = 10, ["Agility"] = 10,
        ["Throwing"] = 6, ["Strength"] = 6, ["Acceleration"] = 6,
    };

    private static readonly Dictionary<string, int> DcWeights = new(StringComparer.Ordinal)
    {
        ["Heading"] = 10, ["Marking"] = 10, ["Tackling"] = 10, ["Concentration"] = 10, ["Decisions"] = 10,
        ["Positioning"] = 10, ["Acceleration"] = 10, ["JumpingReach"] = 10, ["Pace"] = 10, ["Strength"] = 10,
        ["Anticipation"] = 6, ["Agility"] = 6, ["Stamina"] = 6,
    };

    private static readonly Dictionary<string, int> FbWeights = new(StringComparer.Ordinal)
    {
        ["Tackling"] = 10, ["Concentration"] = 10, ["Decisions"] = 10, ["Positioning"] = 10,
        ["Acceleration"] = 10, ["Pace"] = 10,
        ["Marking"] = 6, ["Anticipation"] = 6, ["Agility"] = 6, ["Stamina"] = 6, ["Strength"] = 6,
    };

    private static readonly Dictionary<string, int> DmWeights = new(StringComparer.Ordinal)
    {
        ["Passing"] = 10, ["Tackling"] = 10, ["WorkRate"] = 10, ["Acceleration"] = 10, ["Pace"] = 10,
        ["FirstTouch"] = 6, ["LongShots"] = 6, ["Technique"] = 6, ["Anticipation"] = 6, ["Concentration"] = 6,
        ["Decisions"] = 6, ["Positioning"] = 6, ["Vision"] = 6, ["Agility"] = 6, ["Stamina"] = 6, ["Strength"] = 6,
    };

    private static readonly Dictionary<string, int> McWeights = new(StringComparer.Ordinal)
    {
        ["Passing"] = 10, ["Vision"] = 10, ["Acceleration"] = 10, ["Pace"] = 10,
        ["FirstTouch"] = 6, ["LongShots"] = 6, ["Tackling"] = 6, ["Technique"] = 6, ["Anticipation"] = 6,
        ["Composure"] = 6, ["Decisions"] = 6, ["WorkRate"] = 6, ["Agility"] = 6, ["Stamina"] = 6, ["Strength"] = 6,
    };

    private static readonly Dictionary<string, int> AmcWeights = new(StringComparer.Ordinal)
    {
        ["Acceleration"] = 15, ["Pace"] = 15, ["Passing"] = 10, ["Vision"] = 10,
        ["Dribbling"] = 6, ["Finishing"] = 6, ["FirstTouch"] = 6, ["LongShots"] = 6, ["Technique"] = 6,
        ["Anticipation"] = 6, ["Composure"] = 6, ["Decisions"] = 6, ["Movement"] = 6, ["WorkRate"] = 6,
        ["Agility"] = 6, ["Stamina"] = 6, ["Strength"] = 6,
    };

    private static readonly Dictionary<string, int> WingWeights = new(StringComparer.Ordinal)
    {
        ["Acceleration"] = 21, ["Pace"] = 21, ["Crossing"] = 10, ["Dribbling"] = 10,
        ["FirstTouch"] = 6, ["Technique"] = 6, ["Anticipation"] = 6, ["Composure"] = 6, ["Vision"] = 6,
        ["WorkRate"] = 6, ["Agility"] = 6, ["Stamina"] = 6,
    };

    private static readonly Dictionary<string, int> StWeights = new(StringComparer.Ordinal)
    {
        ["Acceleration"] = 21, ["Pace"] = 21,
        ["Finishing"] = 10, ["FirstTouch"] = 10, ["Heading"] = 10, ["Composure"] = 10, ["Movement"] = 10,
        ["Strength"] = 10,
        ["Dribbling"] = 6, ["Technique"] = 6, ["Anticipation"] = 6, ["Agility"] = 6,
    };

    private static Dictionary<string, int>? TableFor(string? position) => FirstPosition(position) switch
    {
        "GK" => GkWeights,
        "DC" or "SW" => DcWeights,
        "DL" or "DR" or "WBL" or "WBR" => FbWeights,
        "DM" => DmWeights,
        "MC" or "ML" or "MR" => McWeights,
        "AMC" => AmcWeights,
        "AML" or "AMR" => WingWeights,
        "ST" => StWeights,
        _ => null,
    };

    private static string FirstPosition(string? position)
    {
        var text = position?.Trim().ToUpperInvariant() ?? "";
        var split = text.IndexOfAny(new[] { '/', ',', ';', '|', '+', ' ' });
        return split > 0 ? text[..split] : text;
    }

    /// <summary>Attribute keys (without the "Attribute" binding prefix) needed for a position.</summary>
    public static IReadOnlyList<string> GetRequiredAttributes(string position)
    {
        var table = TableFor(position);
        return table is null ? Array.Empty<string>() : table.Keys.ToArray();
    }

    /// <summary>Returns 1..200, or 0 when the position is unknown or too many attributes are missing.</summary>
    public static int Predict(string position, IReadOnlyDictionary<string, int> attributes)
    {
        var table = TableFor(position);
        if (table is null || attributes is null || attributes.Count == 0)
            return 0;

        var weightedSum = 0.0;
        var totalWeight = 0.0;
        var presentWeight = 0.0;
        var present = 0;
        foreach (var (key, weight) in table)
        {
            totalWeight += weight;
            if (!attributes.TryGetValue(key, out var value) || value < 1 || value > 20)
                continue;
            present++;
            presentWeight += weight;
            weightedSum += weight * value;
        }

        if (present < MinAttributeCount || presentWeight < totalWeight * MinWeightCoverage)
            return 0;

        var average = weightedSum / presentWeight;
        var predicted = (int)Math.Round(average * 10.0, MidpointRounding.AwayFromZero);
        return Math.Clamp(predicted, MinScore, MaxScore);
    }
}
