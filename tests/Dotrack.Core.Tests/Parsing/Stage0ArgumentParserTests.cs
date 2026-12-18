using Dotrack.Abstractions.Output;
using Dotrack.Core.Parsing;
using Xunit;

namespace Dotrack.Core.Tests.Parsing;

public sealed class Stage0ArgumentParserTests
{
    [Fact]
    public void Parse_ReadsEnvironmentVariablesWhenCliOptionsOmitted()
    {
        var env = new Dictionary<string, string?>
        {
            ["DOTRACK_NO_PLUGIN"] = "1",
            ["DOTRACK_PROFILE"] = "staging",
            ["DOTRACK_OUTPUT"] = "json",
            ["DOTRACK_VERBOSE"] = "true",
        };

        var result = Stage0ArgumentParser.Parse(
            ["version"],
            key => env.TryGetValue(key, out var val) ? val : null);

        Assert.True(result.NoPlugin);
        Assert.False(result.HasCliNoPlugin);
        Assert.Equal("staging", result.Profile);
        Assert.False(result.HasCliProfile);
        Assert.Equal(OutputFormat.Json, result.OutputFormat);
        Assert.False(result.HasCliOutputFormat);
        Assert.True(result.IsVerbose);
        Assert.False(result.HasCliVerbose);
        Assert.Equal("version", result.FirstCommandToken);
    }

    [Fact]
    public void Parse_CliOptionsOverrideEnvironmentVariablesAndSupportInlineValues()
    {
        var env = new Dictionary<string, string?>
        {
            ["DOTRACK_NO_PLUGIN"] = "true",
            ["DOTRACK_PROFILE"] = "env-profile",
            ["DOTRACK_OUTPUT"] = "json",
            ["DOTRACK_VERBOSE"] = "false",
        };

        var result = Stage0ArgumentParser.Parse(
            ["--no-plugin=false", "--profile=prod", "--output-format", "text", "--verbose", "config", "list"],
            key => env.TryGetValue(key, out var val) ? val : null);

        Assert.False(result.NoPlugin);
        Assert.True(result.HasCliNoPlugin);
        Assert.Equal("prod", result.Profile);
        Assert.True(result.HasCliProfile);
        Assert.Equal(OutputFormat.Text, result.OutputFormat);
        Assert.True(result.HasCliOutputFormat);
        Assert.True(result.IsVerbose);
        Assert.True(result.HasCliVerbose);
        Assert.Equal("config", result.FirstCommandToken);
    }

    [Fact]
    public void Parse_SubcommandLocalOutputFileDoesNotCorruptOutputFormat()
    {
        var result = Stage0ArgumentParser.Parse(
            ["curl", "--output", "out.bin", "--output-format", "json"],
            static _ => null);

        Assert.Equal("curl", result.FirstCommandToken);
        Assert.Equal(OutputFormat.Json, result.OutputFormat);
        Assert.True(result.HasCliOutputFormat);

        var fileOnly = Stage0ArgumentParser.Parse(
            ["curl", "--output", "out.bin"],
            static _ => null);

        Assert.Null(fileOnly.OutputFormat);
        Assert.False(fileOnly.HasCliOutputFormat);
    }

    [Fact]
    public void Parse_StopsAtDoubleDashTerminator()
    {
        var result = Stage0ArgumentParser.Parse(
            ["exec", "--", "--no-plugin", "--verbose", "--help"],
            static _ => null);

        Assert.Equal("exec", result.FirstCommandToken);
        Assert.False(result.NoPlugin);
        Assert.False(result.IsVerbose);
        Assert.False(result.IsHelpRequested);
    }

    [Fact]
    public void Parse_SupportsCustomWhiteLabelPrefixAndHelpVersionFlags()
    {
        var env = new Dictionary<string, string?>
        {
            ["ACME_NO_PLUGIN"] = "true",
            ["ACME_PROFILE"] = "corp",
        };

        var result = Stage0ArgumentParser.Parse(
            ["-h", "--version"],
            key => env.TryGetValue(key, out var val) ? val : null,
            environmentVariablePrefix: "ACME");

        Assert.True(result.NoPlugin);
        Assert.Equal("corp", result.Profile);
        Assert.True(result.IsHelpRequested);
        Assert.True(result.IsVersionRequested);
    }

    [Fact]
    public void Parse_MissingValueBeforeKnownHostSwitch_DoesNotSwallowNoPluginOrHelp()
    {
        var result = Stage0ArgumentParser.Parse(
            ["--profile", "--no-plugin", "--output", "--help"],
            static _ => null);

        Assert.Null(result.Profile);
        Assert.False(result.HasCliProfile);
        Assert.True(result.NoPlugin);
        Assert.True(result.HasCliNoPlugin);
        Assert.Null(result.OutputFormat);
        Assert.True(result.IsHelpRequested);
    }
}
