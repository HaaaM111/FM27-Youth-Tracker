using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public class CaPredictorTests
{
    private static Dictionary<string, int> Fill(string position, int value) =>
        CaPredictor.GetRequiredAttributes(position).ToDictionary(k => k, _ => value);

    [Theory]
    [InlineData("GK")]
    [InlineData("DC")]
    [InlineData("DL")]
    [InlineData("DM")]
    [InlineData("MC")]
    [InlineData("AMC")]
    [InlineData("AML")]
    [InlineData("ST")]
    public void Predict_maps_uniform_attributes_to_reasonable_range(string position)
    {
        Assert.Equal(100, CaPredictor.Predict(position, Fill(position, 10)));
        Assert.Equal(200, CaPredictor.Predict(position, Fill(position, 20)));
        Assert.Equal(20, CaPredictor.Predict(position, Fill(position, 2)));
    }

    [Fact]
    public void Predict_uses_position_specific_weights()
    {
        var forward = Fill("ST", 10);
        var defender = Fill("DC", 10);
        forward["Finishing"] = 20;
        defender["Finishing"] = 20;

        Assert.True(CaPredictor.Predict("ST", forward) > 100);
        Assert.Equal(100, CaPredictor.Predict("DC", defender));
    }

    [Fact]
    public void Predict_returns_zero_for_unknown_position_or_insufficient_attributes()
    {
        Assert.Equal(0, CaPredictor.Predict("", Fill("MC", 12)));
        Assert.Equal(0, CaPredictor.Predict("??", Fill("MC", 12)));
        Assert.Equal(0, CaPredictor.Predict("MC", new Dictionary<string, int>()));
        Assert.Equal(0, CaPredictor.Predict("MC", Fill("MC", 0)));
    }

    [Fact]
    public void Predict_partial_missing_attributes_still_works_when_coverage_is_enough()
    {
        var attrs = Fill("MC", 12);
        attrs.Remove("Agility");
        Assert.Equal(120, CaPredictor.Predict("MC", attrs));
    }

    [Fact]
    public void Predict_clamps_to_200()
    {
        var attrs = Fill("ST", 20);
        Assert.Equal(200, CaPredictor.Predict("ST", attrs));
    }
}
