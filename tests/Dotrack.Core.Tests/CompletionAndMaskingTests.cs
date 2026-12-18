using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Core.Commands;
using Dotrack.Core.Completion;
using Dotrack.Core.Configuration;
using Dotrack.Core.Hosting;
using Xunit;

namespace Dotrack.Core.Tests;

public sealed class CompletionAndMaskingTests : IDisposable
{
    private readonly string _tempHome = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t11-core-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempHome))
        {
            try
            {
                Directory.Delete(_tempHome, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup.
            }
        }
    }

    [Theory]
    [InlineData("auth:token", true)]
    [InlineData("db:password", true)]
    [InlineData("proxy:passwd", true)]
    [InlineData("client:secret", true)]
    [InlineData("feed:apiKey", true)]
    [InlineData("feed:api_key", true)]
    [InlineData("feed:api-key", true)]
    [InlineData("db:connectionString", true)]
    [InlineData("db:connection_string", true)]
    [InlineData("db:connection-string", true)]
    [InlineData("ssh:privateKey", true)]
    [InlineData("ssh:private_key", true)]
    [InlineData("nuget:credential", true)]
    [InlineData("github:pat", true)]
    [InlineData("myPat", true)]
    [InlineData("nuget_pat", true)]
    [InlineData("install:path", false)]
    [InlineData("filePath", false)]
    [InlineData("output:path", false)]
    [InlineData("compatMode", false)]
    [InlineData("urlPattern", false)]
    [InlineData("patchVersion", false)]
    [InlineData("output:format", false)]
    public void SensitiveConfigMasker_MatchesSensitiveKeys_WithoutFalsePositives(string key, bool expectedSensitive)
    {
        Assert.Equal(expectedSensitive, SensitiveConfigMasker.IsSensitiveKey(key));
    }

    [Fact]
    public async Task ConfigGetAndList_MaskSensitiveKeysByDefault_AndRevealWhenRequested()
    {
        Directory.CreateDirectory(_tempHome);
        const string secretVal = "ghp_very_long_secret_token_9876543210";

        Assert.Equal(ExitCodes.Success, (await RunHostAsync(["config", "set", "auth:token", secretVal])).ExitCode);
        Assert.Equal(ExitCodes.Success, (await RunHostAsync(["config", "set", "install:path", "/opt/dotrack"])).ExitCode);

        // 1. config get masks sensitive key by default (fixed mask length, never leaks secret)
        var maskedGet = await RunHostAsync(["config", "get", "auth:token"]);
        Assert.Equal(ExitCodes.Success, maskedGet.ExitCode);
        Assert.Equal(SensitiveConfigMasker.MaskValue, maskedGet.Stdout.Trim());

        var maskedGetJson = await RunHostAsync(["config", "get", "auth:token", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, maskedGetJson.ExitCode);
        using (var doc = JsonDocument.Parse(maskedGetJson.Stdout))
        {
            Assert.Equal(SensitiveConfigMasker.MaskValue, doc.RootElement.GetProperty("value").GetString());
            Assert.True(doc.RootElement.GetProperty("masked").GetBoolean());
        }

        // 2. config get --reveal returns plaintext
        var revealedGet = await RunHostAsync(["config", "get", "auth:token", "--reveal"]);
        Assert.Equal(ExitCodes.Success, revealedGet.ExitCode);
        Assert.Equal(secretVal, revealedGet.Stdout.Trim());

        var revealedGetJson = await RunHostAsync(["config", "get", "auth:token", "--reveal", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, revealedGetJson.ExitCode);
        using (var doc = JsonDocument.Parse(revealedGetJson.Stdout))
        {
            Assert.Equal(secretVal, doc.RootElement.GetProperty("value").GetString());
            Assert.False(doc.RootElement.GetProperty("masked").GetBoolean());
        }

        // 3. Ordinary 'path' key is NOT masked
        var pathGet = await RunHostAsync(["config", "get", "install:path", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, pathGet.ExitCode);
        using (var doc = JsonDocument.Parse(pathGet.Stdout))
        {
            Assert.Equal("/opt/dotrack", doc.RootElement.GetProperty("value").GetString());
            Assert.False(doc.RootElement.GetProperty("masked").GetBoolean());
        }

        // 4. config list masks across table, env, and json formats unless --reveal is passed
        var listTable = await RunHostAsync(["config", "list"]);
        Assert.Equal(ExitCodes.Success, listTable.ExitCode);
        Assert.Contains($"auth:token={SensitiveConfigMasker.MaskValue}", listTable.Stdout, StringComparison.Ordinal);
        Assert.Contains("install:path=/opt/dotrack", listTable.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(secretVal, listTable.Stdout, StringComparison.Ordinal);

        var listEnv = await RunHostAsync(["config", "list", "--format", "env"]);
        Assert.Equal(ExitCodes.Success, listEnv.ExitCode);
        Assert.Contains($"AUTH__TOKEN={SensitiveConfigMasker.MaskValue}", listEnv.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(secretVal, listEnv.Stdout, StringComparison.Ordinal);

        var listJson = await RunHostAsync(["config", "list", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, listJson.ExitCode);
        Assert.DoesNotContain(secretVal, listJson.Stdout, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(listJson.Stdout))
        {
            var tokenEntry = doc.RootElement.GetProperty("entries").EnumerateArray()
                .Single(e => e.GetProperty("key").GetString() == "auth:token");
            Assert.Equal(SensitiveConfigMasker.MaskValue, tokenEntry.GetProperty("value").GetString());
            Assert.True(tokenEntry.GetProperty("masked").GetBoolean());
        }

        var listReveal = await RunHostAsync(["config", "list", "--reveal"]);
        Assert.Equal(ExitCodes.Success, listReveal.ExitCode);
        Assert.Contains($"auth:token={secretVal}", listReveal.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompletionCommands_GenerateBrandedScripts_AndEmitDynamicSuggestions()
    {
        Directory.CreateDirectory(_tempHome);

        // 1. PowerShell / Bash / Zsh script generation respects white-label CommandName
        var ps = await RunHostAsync(["completion", "powershell"], commandName: "acme");
        Assert.Equal(ExitCodes.Success, ps.ExitCode);
        Assert.Contains("Register-ArgumentCompleter", ps.Stdout, StringComparison.Ordinal);
        Assert.Contains("'acme'", ps.Stdout, StringComparison.Ordinal);
        Assert.Contains("__complete", ps.Stdout, StringComparison.Ordinal);

        var bash = await RunHostAsync(["completion", "bash", "--output", "json"], commandName: "acme");
        Assert.Equal(ExitCodes.Success, bash.ExitCode);
        using (var doc = JsonDocument.Parse(bash.Stdout))
        {
            Assert.Equal("bash", doc.RootElement.GetProperty("shell").GetString());
            Assert.Equal("acme", doc.RootElement.GetProperty("commandName").GetString());
            Assert.Contains("complete -o default -F _acme_completions acme", doc.RootElement.GetProperty("script").GetString(), StringComparison.Ordinal);
        }

        var zsh = await RunHostAsync(["completion", "zsh"], commandName: "acme");
        Assert.Equal(ExitCodes.Success, zsh.ExitCode);
        Assert.Contains("#compdef acme", zsh.Stdout, StringComparison.Ordinal);

        // 2. Dynamic completion via `completion suggest` and hidden `__complete` (including Stage 1 placeholder plugin)
        static void RegisterPlaceholder(CommandRegistry commands)
        {
            commands.AddPlaceholderCommand("hello", "Sample plugin greeting", ["hi"], "Sample.Plugin");
        }

        // Top-level built-in + Stage 1 placeholder plugin commands (hidden __complete excluded)
        var rootSuggest = await RunHostAsync(
            ["__complete", "--line", "dotrack ", "--output", "json"],
            configureCommands: RegisterPlaceholder);
        Assert.Equal(ExitCodes.Success, rootSuggest.ExitCode);
        using (var doc = JsonDocument.Parse(rootSuggest.Stdout))
        {
            var labels = doc.RootElement.GetProperty("suggestions").EnumerateArray()
                .Select(e => e.GetProperty("label").GetString()!)
                .ToArray();
            Assert.Contains("config", labels);
            Assert.Contains("version", labels);
            Assert.Contains("completion", labels);
            Assert.Contains("hello", labels);
            Assert.DoesNotContain("__complete", labels);
        }

        // Subcommand completion: "dotrack config "
        var subSuggest = await RunHostAsync(["completion", "suggest", "--line", "dotrack config "]);
        Assert.Equal(ExitCodes.Success, subSuggest.ExitCode);
        Assert.Contains("get", subSuggest.Stdout, StringComparison.Ordinal);
        Assert.Contains("set", subSuggest.Stdout, StringComparison.Ordinal);
        Assert.Contains("list", subSuggest.Stdout, StringComparison.Ordinal);

        // Global --output enum-like value completion: "dotrack version --output "
        var outputValSuggest = await RunHostAsync(["__complete", "--line", "dotrack version --output "]);
        Assert.Equal(ExitCodes.Success, outputValSuggest.ExitCode);
        Assert.Contains("text", outputValSuggest.Stdout, StringComparison.Ordinal);
        Assert.Contains("json", outputValSuggest.Stdout, StringComparison.Ordinal);

        // Enum argument completion: "dotrack completion " -> powershell/bash/zsh (without hidden suggest)
        var shellSuggest = await RunHostAsync(["__complete", "--line", "dotrack completion "]);
        Assert.Equal(ExitCodes.Success, shellSuggest.ExitCode);
        Assert.Contains("powershell", shellSuggest.Stdout, StringComparison.Ordinal);
        Assert.Contains("bash", shellSuggest.Stdout, StringComparison.Ordinal);
        Assert.Contains("zsh", shellSuggest.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("suggest", shellSuggest.Stdout, StringComparison.Ordinal);

        // Prefix completion of placeholder plugin command: "dotrack hel" -> "hello"
        var pluginSuggest = await RunHostAsync(
            ["__complete", "--line", "dotrack hel"],
            configureCommands: RegisterPlaceholder);
        Assert.Equal(ExitCodes.Success, pluginSuggest.ExitCode);
        Assert.Contains("hello", pluginSuggest.Stdout, StringComparison.Ordinal);
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunHostAsync(
        string[] args,
        string commandName = "dotrack",
        Action<CommandRegistry>? configureCommands = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var builder = new DotrackHostBuilder()
            .UseApplicationName("Dotrack")
            .UseCommandName(commandName)
            .UseEnvironmentVariablePrefix("DOTRACK_")
            .UseVersion("0.1.0")
            .UseHomeDirectory(_tempHome)
            .UseEnvironmentVariables(new Dictionary<string, string?>())
            .UseStandardOutput(stdout)
            .UseStandardError(stderr);

        if (configureCommands is not null)
        {
            builder.ConfigureCommands(configureCommands);
        }

        var exitCode = await builder.RunAsync(args).ConfigureAwait(false);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}
