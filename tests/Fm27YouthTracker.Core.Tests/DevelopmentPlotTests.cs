using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public sealed class DevelopmentPlotTests
{
    private static DevelopmentPoint Point(int day, int ca = 0, int predicted = 0, int pa = 0, bool realPa = false, int pace = 0) =>
        new(new DateOnly(2026, 1, day), new PlayerRecord
        {
            Uid = 1, Ca = ca, PredictedCa = predicted, Pa = pa, PaIsReal = realPa,
            Attributes = pace > 0 ? new Dictionary<string, int> { ["Pace"] = pace } : new Dictionary<string, int>(),
        });

    [Fact]
    public void CaSeriesConnectsOnlyConsecutiveSameSourcePoints()
    {
        var points = new[]
        {
            Point(1, ca: 90), Point(2, ca: 92), Point(3, predicted: 95), Point(4, predicted: 97),
            Point(5), Point(6, ca: 100),
        };
        var model = DevelopmentPlot.Build(points, AbilityPlotMetric.Ca);
        Assert.Null(model.UniformKind);
        Assert.True(model.HasValues);
        Assert.Equal(new[] { (0, 1), (2, 3) }, model.Segments);
        Assert.Null(model.Samples[4]);
        Assert.Equal(AbilityKind.Predicted, model.Samples[2]!.Kind);
        Assert.True(model.Min >= 0 && model.Max - model.Min >= 10);
    }

    [Fact]
    public void SingleSourceSeriesHasUniformKindAndFallsBackToPredictedCa()
    {
        var real = DevelopmentPlot.Build(new[] { Point(1, ca: 80), Point(2, ca: 85) }, AbilityPlotMetric.Ca);
        Assert.Equal(AbilityKind.Real, real.UniformKind);
        Assert.Equal(new[] { (0, 1) }, real.Segments);

        var fallback = DevelopmentPlot.Build(new[] { Point(1, predicted: 66), Point(2, predicted: 70) }, AbilityPlotMetric.Ca);
        Assert.Equal(AbilityKind.Predicted, fallback.UniformKind);
        Assert.Equal(66, fallback.Samples[0]!.Value);
        Assert.Equal(60, fallback.Min);
    }

    [Fact]
    public void PaUsesRealVsPerceivedKindAndMissingAttributeBreaksSegments()
    {
        var pa = DevelopmentPlot.Build(new[] { Point(1, pa: 140, realPa: true), Point(2, pa: 135) }, AbilityPlotMetric.Pa);
        Assert.Null(pa.UniformKind);
        Assert.Equal(AbilityKind.Perceived, pa.Samples[1]!.Kind);
        Assert.Empty(pa.Segments);

        var attr = DevelopmentPlot.Build(new[] { Point(1, pace: 10), Point(2), Point(3, pace: 14) },
            AbilityPlotMetric.Attribute, "Pace");
        Assert.Equal(0, attr.Min);
        Assert.Equal(20, attr.Max);
        Assert.Equal(AbilityKind.Real, attr.UniformKind);
        Assert.Null(attr.Samples[1]);
        Assert.Empty(attr.Segments);

        var empty = DevelopmentPlot.Build(new[] { Point(1), Point(2) }, AbilityPlotMetric.Attribute, "Pace");
        Assert.False(empty.HasValues);
        Assert.Empty(empty.Segments);
    }

    [Fact]
    public void ProjectMapsEndpointsAndClampsSingleDaySpan()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 1, 11);
        Assert.Equal((0f, 1f), DevelopmentPlot.Project(start, 70, start, end, 70, 90));
        Assert.Equal((1f, 0f), DevelopmentPlot.Project(end, 90, start, end, 70, 90));
        var mid = DevelopmentPlot.Project(new DateOnly(2026, 1, 6), 80, start, end, 70, 90);
        Assert.Equal(0.5f, mid.X, 5);
        Assert.Equal(0.5f, mid.Y, 5);
        Assert.Equal(0f, DevelopmentPlot.Project(start, 80, start, start, 70, 70).X);
    }
}
