using Fm27YouthTracker.Core;
using Xunit;

namespace Fm27YouthTracker.Core.Tests;

public class CsvCodecTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData(" padded ", "\" padded \"")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Escape_quotes_only_when_needed(string? input, string expected)
    {
        Assert.Equal(expected, CsvCodec.Escape(input));
    }

    [Fact]
    public void ParseLine_roundtrips_special_characters()
    {
        var fields = new[] { "张,郁", "say \"hi\"", "135.5", "plain", "" };
        var line = CsvCodec.Join(fields);
        Assert.Equal(fields, CsvCodec.ParseLine(line));
    }
}
