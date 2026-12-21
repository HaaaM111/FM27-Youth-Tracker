using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public sealed class WorldVisibilityGateTests
{
    [Fact]
    public void WaitsForWorldAndSaveBeforeShowing()
    {
        var gate = new WorldVisibilityGate(1.25);

        Assert.False(gate.Update(false, true, 0));
        Assert.False(gate.Update(true, false, 1));
        Assert.False(gate.Update(true, true, 2));
        Assert.False(gate.Update(true, true, 3.24));
        Assert.True(gate.Update(true, true, 3.25));
    }

    [Fact]
    public void HidesImmediatelyOnLoadingAndWaitsAgain()
    {
        var gate = new WorldVisibilityGate(1);

        Assert.False(gate.Update(true, true, 0));
        Assert.True(gate.Update(true, true, 1));
        Assert.False(gate.Update(false, true, 2));
        Assert.False(gate.Update(true, true, 3));
        Assert.True(gate.Update(true, true, 4));
    }

    [Fact]
    public void ResetsWhenSaveOrClockBecomesUnavailable()
    {
        var gate = new WorldVisibilityGate(1);

        Assert.False(gate.Update(true, true, 10));
        Assert.True(gate.Update(true, true, 11));
        Assert.False(gate.Update(true, false, 12));
        Assert.False(gate.Update(true, true, 13));
        Assert.False(gate.Update(true, true, double.NaN));
        Assert.False(gate.Update(true, true, 5));
        Assert.False(gate.Update(true, true, 4));
        Assert.True(gate.Update(true, true, 5));
    }

    [Fact]
    public void RejectsInvalidDelay()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorldVisibilityGate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorldVisibilityGate(double.NaN));
    }
}
