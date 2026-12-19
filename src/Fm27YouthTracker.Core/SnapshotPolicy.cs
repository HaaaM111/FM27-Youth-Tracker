using System.Globalization;

namespace Fm27YouthTracker.Core;

public sealed record SnapshotMeta(string SnapshotId, string Season);

public static class SnapshotPolicy
{
    public const string TriggerManual = "manual";
    public const string TriggerAutoMonth = "auto_month";
    public const string TriggerAutoSeason = "auto_season";

    public static bool ShouldAutoSnapshot(
        SnapshotFrequency frequency,
        string currentSeason,
        DateOnly gameDate,
        SnapshotMeta? lastSnapshot)
    {
        if (lastSnapshot is null)
            return true;

        if (frequency == SnapshotFrequency.Season)
            return !string.Equals(lastSnapshot.Season, currentSeason, StringComparison.Ordinal);

        var lastDate = ParseSnapshotDate(lastSnapshot.SnapshotId);
        return lastDate.Year != gameDate.Year || lastDate.Month != gameDate.Month;
    }

    public static DateOnly ParseSnapshotDate(string snapshotId) =>
        DateOnly.ParseExact(snapshotId, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string FormatSnapshotDate(DateOnly gameDate) =>
        gameDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string FormatSeason(DateOnly gameDate)
    {
        var startYear = gameDate.Month >= 7 ? gameDate.Year : gameDate.Year - 1;
        return $"{startYear}-{(startYear + 1) % 100:00}";
    }
}
