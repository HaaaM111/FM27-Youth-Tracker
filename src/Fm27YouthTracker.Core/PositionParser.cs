namespace Fm27YouthTracker.Core;

public static class PositionParser
{
    private static readonly Dictionary<string, string> PositionLabels = new(StringComparer.Ordinal)
    {
        ["门将"] = "GK",
        ["中后卫"] = "DC",
        ["清道夫"] = "SW",
        ["左后卫"] = "DL",
        ["右后卫"] = "DR",
        ["左翼卫"] = "WBL",
        ["右翼卫"] = "WBR",
        ["后腰"] = "DM",
        ["中场 (中)"] = "MC",
        ["中场 (左)"] = "ML",
        ["中场 (右)"] = "MR",
        ["攻击型中场 (中)"] = "AMC",
        ["攻击型中场 (左)"] = "AML",
        ["攻击型中场 (右)"] = "AMR",
        ["前腰"] = "AMC",
        ["前腰 (中)"] = "AMC",
        ["前腰 (左)"] = "AML",
        ["前腰 (右)"] = "AMR",
        ["后卫 (中)"] = "DC",
        ["后卫 (左)"] = "DL",
        ["后卫 (右)"] = "DR",
        ["前锋"] = "ST",
        ["前锋 (中)"] = "ST",
        ["中锋"] = "ST",
        ["右左"] = "DR",
        ["左右"] = "DL",
        ["中左"] = "DC",
        ["中右"] = "DC",
        ["左中"] = "DL",
        ["右中"] = "DR",
        ["左"] = "DL",
        ["右"] = "DR",
        ["中"] = "DC",
        ["AM (C)"] = "AMC",
        ["AM (L)"] = "AML",
        ["AM (R)"] = "AMR",
        ["M (C)"] = "MC",
        ["M (L)"] = "ML",
        ["M (R)"] = "MR",
        ["D (C)"] = "DC",
        ["D (L)"] = "DL",
        ["D (R)"] = "DR",
        ["WB (L)"] = "WBL",
        ["WB (R)"] = "WBR",
        ["ST (C)"] = "ST",
    };

    private static readonly HashSet<string> PositionAbbreviations = new(StringComparer.Ordinal)
    {
        "GK", "DC", "SW", "DL", "DR", "WBL", "WBR", "DM", "MC", "ML", "MR",
        "AMC", "AML", "AMR", "ST",
    };

    private static readonly string[] PositionLabelKeysByLength =
        PositionLabels.Keys.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).ToArray();

    private static readonly char[] PositionSeparators = { '/', ',', ';', '|', '+', '&', ' ' };

    public static string Resolve(string? shortPos, int mask)
    {
        if (!string.IsNullOrEmpty(shortPos))
        {
            var normalized = NormalizeText(shortPos);
            if (TryResolveText(normalized, out var abbr))
                return abbr;
        }
        return MaskToAbbreviation(mask);
    }

    public static string NormalizeText(string text) => text
        .Replace("（", "(").Replace("）", ")")
        .Replace("／", "/").Replace("，", ",").Replace("、", ",")
        .Replace("；", ";").Replace("｜", "|").Replace("　", " ")
        .Trim();

    public static bool TryResolveText(string normalized, out string abbr)
    {
        if (PositionLabels.TryGetValue(normalized, out abbr))
            return true;
        var parts = normalized.Split(PositionSeparators, StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in parts)
        {
            var part = raw.Trim();
            if (part.Length == 0)
                continue;
            if (PositionLabels.TryGetValue(part, out abbr))
                return true;
            var upper = part.ToUpperInvariant();
            if (PositionAbbreviations.Contains(upper))
            {
                abbr = upper;
                return true;
            }
            if (!string.IsNullOrEmpty(upper) && PositionLabels.TryGetValue(upper, out abbr))
                return true;
            var partCompact = part.Replace(" ", "");
            foreach (var key in PositionLabelKeysByLength)
            {
                if (part.Contains(key, StringComparison.Ordinal) ||
                    (key.IndexOf(' ') >= 0 && partCompact.Contains(CompactKey(key), StringComparison.Ordinal)))
                {
                    abbr = PositionLabels[key];
                    return true;
                }
            }
            if (part.All(c => c is >= 'A' and <= 'Z'))
            {
                string? matched = null;
                foreach (var candidate in PositionAbbreviations)
                {
                    if (upper.StartsWith(candidate, StringComparison.Ordinal) &&
                        (matched is null || candidate.Length > matched.Length))
                        matched = candidate;
                }
                if (matched is not null)
                {
                    abbr = matched;
                    return true;
                }
            }
        }
        var normalizedCompact = normalized.Replace(" ", "");
        foreach (var key in PositionLabelKeysByLength)
        {
            if (key.Length >= 2 && (normalized.Contains(key, StringComparison.Ordinal) ||
                (key.IndexOf(' ') >= 0 && normalizedCompact.Contains(CompactKey(key), StringComparison.Ordinal))))
            {
                abbr = PositionLabels[key];
                return true;
            }
        }
        abbr = "";
        return false;
    }

    private static readonly Dictionary<string, string> CompactKeys = BuildCompactKeys();

    private static Dictionary<string, string> BuildCompactKeys()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in PositionLabels.Keys)
            map[key] = key.Replace(" ", "");
        return map;
    }

    private static string CompactKey(string key) => CompactKeys[key];

    public static string MaskToAbbreviation(int mask)
    {
        if ((mask & 1) != 0) return "GK";
        if ((mask & 16) != 0) return "DC";
        if ((mask & 8) != 0) return "DL";
        if ((mask & 4) != 0) return "DR";
        if ((mask & 64) != 0) return "WBL";
        if ((mask & 32) != 0) return "WBR";
        if ((mask & 128) != 0) return "DM";
        if ((mask & 1024) != 0) return "MC";
        if ((mask & 512) != 0) return "ML";
        if ((mask & 256) != 0) return "MR";
        if ((mask & 8192) != 0) return "AMC";
        if ((mask & 4096) != 0) return "AML";
        if ((mask & 2048) != 0) return "AMR";
        if ((mask & 16384) != 0) return "ST";
        if ((mask & 32768) != 0) return "ST";
        if ((mask & 65536) != 0) return "ST";
        return "";
    }
}
