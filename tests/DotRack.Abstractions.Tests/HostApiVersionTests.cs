using DotRack.Abstractions.Host;
using Xunit;

namespace DotRack.Abstractions.Tests;

public sealed class HostApiVersionTests
{
    [Fact]
    public void Current_IsZeroPointOne()
    {
        Assert.Equal("0.1", HostApiVersion.CurrentVersionString);
        Assert.Equal(new HostApiVersion(0, 1), HostApiVersion.Current);
        Assert.Equal(0, HostApiVersion.Current.Major);
        Assert.Equal(1, HostApiVersion.Current.Minor);
        Assert.Equal("0.1", HostApiVersion.Current.ToString());
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(-2, -3)]
    public void Constructor_NegativeComponents_ThrowsArgumentOutOfRangeException(int major, int minor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HostApiVersion(major, minor));
    }

    [Theory]
    [InlineData("0.1", 0, 1)]
    [InlineData("1.0", 1, 0)]
    [InlineData(" 2.15 ", 2, 15)]
    [InlineData("10.20", 10, 20)]
    public void ParseAndTryParse_ValidInputs_ReturnExpectedVersion(string input, int expectedMajor, int expectedMinor)
    {
        var parsed = HostApiVersion.Parse(input);
        Assert.Equal(expectedMajor, parsed.Major);
        Assert.Equal(expectedMinor, parsed.Minor);

        var ok = HostApiVersion.TryParse(input, out var tryParsed);
        Assert.True(ok);
        Assert.Equal(parsed, tryParsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("0.1.0")]
    [InlineData("-1.0")]
    [InlineData("1.-1")]
    [InlineData("1.a")]
    [InlineData("a.1")]
    [InlineData("1.")]
    [InlineData(".1")]
    [InlineData("1..2")]
    [InlineData("+1.0")]
    public void TryParse_InvalidInputs_ReturnsFalse(string? input)
    {
        var ok = HostApiVersion.TryParse(input, out var parsed);
        Assert.False(ok);
        Assert.Equal(default, parsed);
    }

    [Fact]
    public void Parse_InvalidFormat_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => HostApiVersion.Parse("1.2.3"));
    }

    [Theory]
    [InlineData("0.1", "0.1", true)]
    [InlineData("0.1", "0.2", false)]
    [InlineData("0.2", "0.1", false)]
    [InlineData("0.1", "1.0", false)]
    [InlineData("1.0", "0.1", false)]
    [InlineData("1.0", "1.0", true)]
    [InlineData("1.2", "1.0", true)]
    [InlineData("1.2", "1.2", true)]
    [InlineData("1.2", "1.3", false)]
    [InlineData("2.0", "1.0", false)]
    [InlineData("2.5", "2.1", true)]
    public void Compatibility_FollowsZeroXStrictAndSemVerOnePlusRules(
        string hostVersionString,
        string pluginVersionString,
        bool expectedCompatible)
    {
        var hostVersion = HostApiVersion.Parse(hostVersionString);
        var pluginVersion = HostApiVersion.Parse(pluginVersionString);

        Assert.Equal(expectedCompatible, hostVersion.IsCompatibleWith(pluginVersion));
        Assert.Equal(expectedCompatible, HostApiVersion.IsCompatible(hostVersion, pluginVersion));
    }

    [Fact]
    public void ComparisonOperators_OrderVersionsCorrectly()
    {
        var v01 = new HostApiVersion(0, 1);
        var v02 = new HostApiVersion(0, 2);
        var v10 = new HostApiVersion(1, 0);

        Assert.True(v01 < v02);
        Assert.True(v01 <= v02);
        Assert.True(v02 <= new HostApiVersion(0, 2));
        Assert.True(v10 > v02);
        Assert.True(v10 >= v02);
        Assert.True(v10 >= new HostApiVersion(1, 0));
        Assert.True(v01.CompareTo(v02) < 0);
        Assert.Equal(0, v02.CompareTo(new HostApiVersion(0, 2)));
        Assert.True(v10.CompareTo(v02) > 0);
    }
}
