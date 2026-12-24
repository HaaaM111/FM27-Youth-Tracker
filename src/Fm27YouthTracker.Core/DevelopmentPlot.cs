namespace Fm27YouthTracker.Core;

public enum AbilityPlotMetric
{
    Ca,
    Pa,
    Attribute,
}

public sealed record AbilityPlotSample(DateOnly Date, int Value, AbilityKind Kind);

public sealed record AbilityPlotModel(
    IReadOnlyList<AbilityPlotSample?> Samples,
    int Min,
    int Max,
    AbilityKind? UniformKind,
    IReadOnlyList<(int From, int To)> Segments)
{
    public bool HasValues => UniformKind.HasValue || Samples.Any(s => s is not null);
}

public static class DevelopmentPlot
{
    public static AbilityPlotModel Build(
        IReadOnlyList<DevelopmentPoint> points, AbilityPlotMetric metric, string? attribute = null)
    {
        var samples = points.Select(p => Sample(p, metric, attribute)).ToArray();
        var values = samples.Where(s => s is not null).Select(s => s!.Value).ToList();
        if (values.Count == 0)
            return new AbilityPlotModel(samples, 0, 1, null, Array.Empty<(int, int)>());

        var kinds = samples.Where(s => s is not null).Select(s => s!.Kind).Distinct().ToArray();
        var uniform = kinds.Length == 1 ? kinds[0] : (AbilityKind?)null;

        var min = metric == AbilityPlotMetric.Attribute
            ? 0
            : Math.Max(0, values.Min() / 5 * 5 - 5);
        var max = metric == AbilityPlotMetric.Attribute
            ? 20
            : Math.Max(min + 10, (values.Max() + 9) / 5 * 5);

        var segments = new List<(int From, int To)>();
        int previous = -1;
        for (var i = 0; i < samples.Length; i++)
        {
            var current = samples[i];
            if (current is null)
            {
                previous = -1;
                continue;
            }
            if (previous >= 0 && samples[previous]!.Kind == current.Kind)
                segments.Add((previous, i));
            previous = i;
        }
        return new AbilityPlotModel(samples, min, max, uniform, segments);
    }

    public static (float X, float Y) Project(
        DateOnly date, int value, DateOnly firstDate, DateOnly lastDate, int min, int max)
    {
        var days = Math.Max(1, lastDate.DayNumber - firstDate.DayNumber);
        var span = Math.Max(1, max - min);
        return ((date.DayNumber - firstDate.DayNumber) / (float)days, 1f - (value - min) / (float)span);
    }

    private static AbilityPlotSample? Sample(DevelopmentPoint point, AbilityPlotMetric metric, string? attribute)
    {
        var p = point.Player;
        if (metric == AbilityPlotMetric.Attribute || attribute is not null)
        {
            var key = attribute ?? "";
            return p.Attributes.TryGetValue(key, out var value)
                ? new AbilityPlotSample(point.Date, value, AbilityKind.Real) : null;
        }
        if (metric == AbilityPlotMetric.Ca)
        {
            if (p.Ca > 0) return new AbilityPlotSample(point.Date, p.Ca, AbilityKind.Real);
            if (p.PredictedCa > 0) return new AbilityPlotSample(point.Date, p.PredictedCa, AbilityKind.Predicted);
            return null;
        }
        return p.Pa > 0 ? new AbilityPlotSample(point.Date, p.Pa, p.PaIsReal ? AbilityKind.Real : AbilityKind.Perceived) : null;
    }
}
