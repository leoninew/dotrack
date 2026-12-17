using System.Text.Json;
using DotRack.Abstractions.Commands;
using DotRack.Core.Configuration;
using DotRack.Core.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DotRack.Core.Tests.Hosting;

public sealed class DotRackHostBuilderAndBuiltInCommandsTests : IDisposable
{
    private readonly string _tempHome;

    public DotRackHostBuilderAndBuiltInCommandsTests()
    {
        _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-host-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempHome);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempHome))
        {
            Directory.Delete(_tempHome, recursive: true);
        }
    }

    [Fact]
    public async Task VersionCommandAndRootVersionFlag_OutputIdenticalJsonAndText()
    {
        var (code1, out1, err1) = await RunHostAsync(["version", "--output", "json"]);
        var (code2, out2, err2) = await RunHostAsync(["--version", "--output", "json"]);

        Assert.Equal(ExitCodes.Success, code1);
        Assert.Equal(ExitCodes.Success, code2);
        Assert.Empty(err1);
        Assert.Empty(err2);
        Assert.Equal(out1, out2);

        using var doc = JsonDocument.Parse(out1);
        Assert.Equal("DotRack", doc.RootElement.GetProperty("applicationName").GetString());
        Assert.Equal("dotrack", doc.RootElement.GetProperty("commandName").GetString());
        Assert.Equal("0.1.0", doc.RootElement.GetProperty("version").GetString());
        Assert.Equal(DotRack.Abstractions.Host.HostApiVersion.CurrentVersionString, doc.RootElement.GetProperty("hostApiVersion").GetString());

#if NET10_0_OR_GREATER
        Assert.Equal("net10.0", doc.RootElement.GetProperty("targetFramework").GetString());
#else
        Assert.Equal("net8.0", doc.RootElement.GetProperty("targetFramework").GetString());
#endif

        var (codeText, outText, errText) = await RunHostAsync(["version"]);
        Assert.Equal(ExitCodes.Success, codeText);
        Assert.Empty(errText);
        Assert.Contains("DotRack (dotrack)", outText, StringComparison.Ordinal);
        Assert.Contains("Host API Version", outText, StringComparison.Ordinal);
    }

    [Fact]
    public void HostMetadata_DefaultVersion_ResolvesFromAssemblyMetadata()
    {
        var metadata = new HostMetadata();
        var informational = typeof(HostMetadata).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .Single()
            .InformationalVersion;
        var expected = informational.Split('+', 2)[0];

        Assert.False(string.IsNullOrWhiteSpace(expected));
        Assert.Equal(expected, metadata.Version);
    }

    [Fact]
    public async Task ConfigGroupCommand_WithoutSubcommand_RendersHelpListingAllSixSubcommands()
    {
        var (code, stdout, stderr) = await RunHostAsync(["config"]);

        Assert.Equal(ExitCodes.Success, code);
        Assert.Empty(stderr);
        foreach (var sub in new[] { "get", "set", "unset", "list", "reset", "path" })
        {
            Assert.Contains(sub, stdout, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ConfigLifecycle_SetGetListUnsetResetPath_SupportsProfilesBaseBatchAndFormats()
    {
        // 1. config set <key> <value> on --base
        var (setBaseCode, _, setBaseErr) = await RunHostAsync(["config", "set", "api:url", "https://base.local", "--base"]);
        Assert.Equal(ExitCodes.Success, setBaseCode);
        Assert.Empty(setBaseErr);

        // 2. config set batch k=v on --profile staging (including __ normalization and value containing '=')
        var (setBatchCode, setBatchOut, setBatchErr) = await RunHostAsync(
            ["config", "set", "api__url=https://staging.local", "auth:token=abc=def==", "--profile", "staging", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, setBatchCode);
        Assert.Empty(setBatchErr);
        using (var setDoc = JsonDocument.Parse(setBatchOut))
        {
            Assert.Equal("Profile:staging", setDoc.RootElement.GetProperty("scope").GetString());
            Assert.Equal("abc=def==", setDoc.RootElement.GetProperty("updated").GetProperty("auth:token").GetString());
        }

        // 3. config get --show-source (text + json) on staging profile
        var (getTextCode, getTextOut, _) = await RunHostAsync(["config", "get", "api:url", "--profile", "staging", "--show-source"]);
        Assert.Equal(ExitCodes.Success, getTextCode);
        Assert.Equal($"https://staging.local (Profile:staging){Environment.NewLine}", getTextOut);

        var (getJsonCode, getJsonOut, _) = await RunHostAsync(["config", "get", "auth__token", "--profile", "staging", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, getJsonCode);
        using (var getDoc = JsonDocument.Parse(getJsonOut))
        {
            Assert.Equal(SensitiveConfigMasker.MaskValue, getDoc.RootElement.GetProperty("value").GetString());
            Assert.True(getDoc.RootElement.GetProperty("masked").GetBoolean());
            Assert.Equal("Profile:staging", getDoc.RootElement.GetProperty("source").GetString());
        }

        var (getRevealCode, getRevealOut, _) = await RunHostAsync(["config", "get", "auth__token", "--profile", "staging", "--reveal", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, getRevealCode);
        using (var getRevealDoc = JsonDocument.Parse(getRevealOut))
        {
            Assert.Equal("abc=def==", getRevealDoc.RootElement.GetProperty("value").GetString());
            Assert.False(getRevealDoc.RootElement.GetProperty("masked").GetBoolean());
            Assert.Equal("Profile:staging", getRevealDoc.RootElement.GetProperty("source").GetString());
        }

        // 4. config get missing key -> exit code 1 with error on stderr
        var (missingCode, missingOut, missingErr) = await RunHostAsync(["config", "get", "does:not:exist"]);
        Assert.Equal(ExitCodes.RuntimeError, missingCode);
        Assert.Empty(missingOut);
        Assert.Contains("does:not:exist", missingErr, StringComparison.Ordinal);

        // 5. config list --show-source, --format env, --output json
        var (listSrcCode, listSrcOut, _) = await RunHostAsync(["config", "list", "--profile", "staging", "--show-source"]);
        Assert.Equal(ExitCodes.Success, listSrcCode);
        Assert.Contains("api:url=https://staging.local [Profile:staging]", listSrcOut, StringComparison.Ordinal);

        var (listEnvCode, listEnvOut, _) = await RunHostAsync(["config", "list", "--profile", "staging", "--format", "env"]);
        Assert.Equal(ExitCodes.Success, listEnvCode);
        Assert.Contains("API__URL=https://staging.local", listEnvOut, StringComparison.Ordinal);
        Assert.Contains($"AUTH__TOKEN={SensitiveConfigMasker.MaskValue}", listEnvOut, StringComparison.Ordinal);

        var (listEnvRevealCode, listEnvRevealOut, _) = await RunHostAsync(["config", "list", "--profile", "staging", "--format", "env", "--reveal"]);
        Assert.Equal(ExitCodes.Success, listEnvRevealCode);
        Assert.Contains("AUTH__TOKEN=abc=def==", listEnvRevealOut, StringComparison.Ordinal);

        var (listJsonCode, listJsonOut, _) = await RunHostAsync(["config", "list", "--profile", "staging", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, listJsonCode);
        using (var listDoc = JsonDocument.Parse(listJsonOut))
        {
            Assert.Equal("staging", listDoc.RootElement.GetProperty("activeProfile").GetString());
            Assert.True(listDoc.RootElement.GetProperty("entries").GetArrayLength() >= 3);
        }

        // 6. config unset removes staging override so base value becomes effective again
        var (unsetCode, _, _) = await RunHostAsync(["config", "unset", "api:url", "--profile", "staging"]);
        Assert.Equal(ExitCodes.Success, unsetCode);

        var (afterUnsetCode, afterUnsetOut, _) = await RunHostAsync(["config", "get", "api:url", "--profile", "staging", "--show-source"]);
        Assert.Equal(ExitCodes.Success, afterUnsetCode);
        Assert.Equal($"https://base.local (BaseConfig){Environment.NewLine}", afterUnsetOut);

        // 7. config reset --yes clears staging profile
        var (resetCode, _, _) = await RunHostAsync(["config", "reset", "--profile", "staging", "--yes"]);
        Assert.Equal(ExitCodes.Success, resetCode);

        var (afterResetCode, _, _) = await RunHostAsync(["config", "get", "auth:token", "--profile", "staging"]);
        Assert.Equal(ExitCodes.RuntimeError, afterResetCode);

        // 8. config path (json + text) shows DOTRACK_HOME provenance and active profile file
        var (pathJsonCode, pathJsonOut, pathJsonErr) = await RunHostAsync(["config", "path", "--profile", "staging", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, pathJsonCode);
        Assert.Empty(pathJsonErr);
        using (var pathDoc = JsonDocument.Parse(pathJsonOut))
        {
            Assert.Equal(_tempHome, pathDoc.RootElement.GetProperty("home").GetProperty("path").GetString());
            Assert.Equal("Environment(DOTRACK_HOME)", pathDoc.RootElement.GetProperty("home").GetProperty("source").GetString());
            Assert.Equal("staging", pathDoc.RootElement.GetProperty("activeProfile").GetString());
            Assert.EndsWith("staging.json", pathDoc.RootElement.GetProperty("activeProfileFile").GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ConfigInvalidUsageAndCorruptedFile_ReturnAccurateExitCodes()
    {
        // Invalid config set syntax (single arg without '=') -> exit code 2
        var (badSetCode, badSetOut, badSetErr) = await RunHostAsync(["config", "set", "missing-value"]);
        Assert.Equal(ExitCodes.UsageError, badSetCode);
        Assert.Empty(badSetOut);
        Assert.Contains("Invalid assignment", badSetErr, StringComparison.Ordinal);

        // Invalid config list --format -> exit code 2
        var (badFmtCode, badFmtOut, badFmtErr) = await RunHostAsync(["config", "list", "--format", "xml"]);
        Assert.Equal(ExitCodes.UsageError, badFmtCode);
        Assert.Empty(badFmtOut);
        Assert.Contains("--format", badFmtErr, StringComparison.Ordinal);

        // Corrupted config.json -> exit code 1 with file path on stderr
        var configDir = Path.Combine(_tempHome, "config");
        Directory.CreateDirectory(configDir);
        var configFile = Path.Combine(configDir, "config.json");
        File.WriteAllText(configFile, "{ broken json");

        var (corruptCode, corruptOut, corruptErr) = await RunHostAsync(["config", "list"]);
        Assert.Equal(ExitCodes.RuntimeError, corruptCode);
        Assert.Empty(corruptOut);
        Assert.Contains(configFile, corruptErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PluginBootstrapHook_RunsNormallyAndIsCompletelyBypassedByNoPluginFlagOrEnv()
    {
        var probe = new ProbePluginBootstrapHook();

        // Normal invocation triggers plugin hook and registers plugin command
        var (normalCode, normalOut, normalErr) = await RunHostAsync(
            ["probe-cmd"],
            configureHost: builder => builder.AddPluginBootstrapHook(probe));

        Assert.Equal(ExitCodes.Success, normalCode);
        Assert.Empty(normalErr);
        Assert.Equal(1, probe.InvocationCount);
        Assert.Equal($"probe-ok{Environment.NewLine}", normalOut);

        // CLI --no-plugin bypasses plugin hook completely (0 invocations)
        probe.Reset();
        var (cliNoPluginCode, _, _) = await RunHostAsync(
            ["version", "--no-plugin"],
            configureHost: builder => builder.AddPluginBootstrapHook(probe));

        Assert.Equal(ExitCodes.Success, cliNoPluginCode);
        Assert.Equal(0, probe.InvocationCount);

        // Environment DOTRACK_NO_PLUGIN=1 bypasses plugin hook completely (0 invocations)
        probe.Reset();
        var (envNoPluginCode, _, _) = await RunHostAsync(
            ["version"],
            extraEnv: new Dictionary<string, string?> { ["DOTRACK_NO_PLUGIN"] = "1" },
            configureHost: builder => builder.AddPluginBootstrapHook(probe));

        Assert.Equal(ExitCodes.Success, envNoPluginCode);
        Assert.Equal(0, probe.InvocationCount);
    }

    [Fact]
    public async Task WhiteLabelHostAndStderrLogger_KeepStdoutPureJsonUnderVerboseLogging()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var env = new Dictionary<string, string?>
        {
            ["ACME_HOME"] = _tempHome,
        };

        var exitCode = await new DotRackHostBuilder()
            .UseApplicationName("Acme CLI")
            .UseCommandName("acme")
            .UseEnvironmentVariablePrefix("ACME_")
            .UseVersion("2.3.4")
            .UseEnvironmentVariables(env)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .AddCommand<LoggingJsonCommand>()
            .RunAsync(["log-check", "--output", "json", "--verbose"]);

        Assert.Equal(ExitCodes.Success, exitCode);

        // stdout must contain ONLY valid JSON with zero log pollution
        using var doc = JsonDocument.Parse(stdout.ToString());
        Assert.Equal("Acme CLI", doc.RootElement.GetProperty("app").GetString());
        Assert.Equal("2.3.4", doc.RootElement.GetProperty("version").GetString());

        // stderr must receive Debug and Warning ILogger messages
        var errText = stderr.ToString();
        Assert.Contains("debug-trace-to-stderr", errText, StringComparison.Ordinal);
        Assert.Contains("warning-trace-to-stderr", errText, StringComparison.Ordinal);
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunHostAsync(
        IReadOnlyList<string> args,
        Dictionary<string, string?>? extraEnv = null,
        Action<DotRackHostBuilder>? configureHost = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTRACK_HOME"] = _tempHome,
        };

        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv)
            {
                env[key] = value;
            }
        }

        var builder = new DotRackHostBuilder()
            .UseVersion("0.1.0")
            .UseEnvironmentVariables(env)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr);

        configureHost?.Invoke(builder);

        var code = await builder.RunAsync(args);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private sealed class ProbePluginBootstrapHook : IPluginBootstrapHook
    {
        public int InvocationCount { get; private set; }

        public void Reset() => InvocationCount = 0;

        public void Configure(PluginBootstrapContext context)
        {
            InvocationCount++;
            context.Commands.AddCommand("probe-cmd", cmd => cmd.WithHandler((ctx, _) =>
            {
                ctx.Output.WriteResultLine("probe-ok");
                return Task.FromResult(ExitCodes.Success);
            }));
        }
    }

    [Command("log-check")]
    private sealed class LoggingJsonCommand(ILogger<LoggingJsonCommand> logger) : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            logger.LogDebug("debug-trace-to-stderr");
            logger.LogWarning("warning-trace-to-stderr");
            context.Output.WriteJson(new
            {
                App = context.Host.ApplicationName,
                Version = context.Host.Version,
            });
            return Task.FromResult(ExitCodes.Success);
        }
    }
}
