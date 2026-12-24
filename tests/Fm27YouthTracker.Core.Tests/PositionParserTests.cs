using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public sealed class PositionParserTests
{
    [Theory]
    [InlineData("门将", "GK")]
    [InlineData("中后卫", "DC")]
    [InlineData("前腰（右）", "AMR")]
    [InlineData("前锋", "ST")]
    [InlineData("AM (C)", "AMC")]
    [InlineData("WB (L)", "WBL")]
    [InlineData("ST", "ST")]
    [InlineData("DC / DM", "DC")]
    public void ResolvesChineseEnglishAndMultiPositionStrings(string input, string expected)
    {
        Assert.Equal(expected, PositionParser.Resolve(input, 0));
    }

    [Fact]
    public void FallsBackToMaskWhenTextMissingOrUnknown()
    {
        Assert.Equal("DC", PositionParser.Resolve("未知位置XYZ中文不存在", 16));
        Assert.Equal("GK", PositionParser.Resolve("", 1));
        Assert.Equal("ST", PositionParser.Resolve(null, 16384));
        Assert.Equal("", PositionParser.Resolve("", 0));
    }

    [Theory]
    [InlineData("（左）", "(")]
    [InlineData("／", "/")]
    [InlineData("、", ",")]
    [InlineData("　", " ")]
    public void NormalizesFullWidthCharacters(string input, string expectedFragment)
    {
        Assert.Contains(expectedFragment, PositionParser.NormalizeText("前腰" + input + "左"));
    }

    [Fact]
    public void MaskPriorityMatchesGoalkeeperAndOutfieldBits()
    {
        Assert.Equal("GK", PositionParser.MaskToAbbreviation(1 | 16384));
        Assert.Equal("WBL", PositionParser.MaskToAbbreviation(64));
        Assert.Equal("DM", PositionParser.MaskToAbbreviation(128));
        Assert.Equal("MC", PositionParser.MaskToAbbreviation(1024));
    }
}
