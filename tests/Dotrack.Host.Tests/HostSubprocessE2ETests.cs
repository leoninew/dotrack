using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Xunit;

namespace Dotrack.Host.Tests;

public sealed class HostSubprocessE2ETests : IDisposable
{
    private readonly string _tempHome;
    private readonly string _hostAssemblyPath;

    public HostSubprocessE2ETests()
    {
        _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempHome);

        // AppContext.BaseDirectory contains the matching TFM build (net8.0 or net10.0) of Dotrack.Host.dll.
        _hostAssemblyPath = Path.Combine(AppContext.BaseDirectory, "Dotrack.Host.dll");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempHome))
        {
            Directory.Delete(_tempHome, recursive: true);
        }
    }

    [Fact]
    public async Task Subprocess_ExitCode0_HelpVersionAndFullConfigLifecycle()
    {
        Assert.True(File.Exists(_hostAssemblyPath), $"Expected host assembly at '{_hostAssemblyPath}'.");

        // --help
        var help = await RunHostProcessAsync(["--help"]);
        Assert.Equal(ExitCodes.Success, help.ExitCode);
        Assert.Contains("version", help.Stdout, StringComparison.Ordinal);
        Assert.Contains("config", help.Stdout, StringComparison.Ordinal);

        // version & --version match and report current TFM (net8.0 or net10.0)
        var ver = await RunHostProcessAsync(["version", "--output", "json"]);
        var verFlag = await RunHostProcessAsync(["--version", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, ver.ExitCode);
        Assert.Equal(ExitCodes.Success, verFlag.ExitCode);
        Assert.Empty(ver.Stderr);
        Assert.Equal(ver.Stdout, verFlag.Stdout);

        using (var verDoc = JsonDocument.Parse(ver.Stdout))
        {
            Assert.Equal("dotrack", verDoc.RootElement.GetProperty("commandName").GetString());
#if NET10_0_OR_GREATER
            Assert.Equal("net10.0", verDoc.RootElement.GetProperty("targetFramework").GetString());
#else
            Assert.Equal("net8.0", verDoc.RootElement.GetProperty("targetFramework").GetString());
#endif
        }

        // config set / get / list / unset / reset / path
        var setRes = await RunHostProcessAsync(["config", "set", "api:url", "https://e2e.example.com"]);
        Assert.Equal(ExitCodes.Success, setRes.ExitCode);

        var getRes = await RunHostProcessAsync(["config", "get", "api:url"]);
        Assert.Equal(ExitCodes.Success, getRes.ExitCode);
        Assert.Equal("https://e2e.example.com", getRes.Stdout.Trim());

        var listRes = await RunHostProcessAsync(["config", "list", "--show-source"]);
        Assert.Equal(ExitCodes.Success, listRes.ExitCode);
        Assert.Contains("api:url=https://e2e.example.com [Profile:default]", listRes.Stdout, StringComparison.Ordinal);

        var pathRes = await RunHostProcessAsync(["config", "path", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, pathRes.ExitCode);
        using (var pathDoc = JsonDocument.Parse(pathRes.Stdout))
        {
            Assert.Equal(_tempHome, pathDoc.RootElement.GetProperty("home").GetProperty("path").GetString());
        }

        var unsetRes = await RunHostProcessAsync(["config", "unset", "api:url"]);
        Assert.Equal(ExitCodes.Success, unsetRes.ExitCode);

        var resetRes = await RunHostProcessAsync(["config", "reset", "--yes"]);
        Assert.Equal(ExitCodes.Success, resetRes.ExitCode);
    }

    [Fact]
    public async Task Subprocess_ExitCode2_UnknownOptionInvalidFormatAndMissingRequiredArg()
    {
        var unknownOpt = await RunHostProcessAsync(["config", "--unknown-option"]);
        Assert.Equal(ExitCodes.UsageError, unknownOpt.ExitCode);
        Assert.Empty(unknownOpt.Stdout);
        Assert.Contains("--unknown-option", unknownOpt.Stderr, StringComparison.Ordinal);

        var badFormat = await RunHostProcessAsync(["version", "--output", "yaml"]);
        Assert.Equal(ExitCodes.UsageError, badFormat.ExitCode);
        Assert.Empty(badFormat.Stdout);
        Assert.Contains("--output", badFormat.Stderr, StringComparison.Ordinal);

        var missingArg = await RunHostProcessAsync(["config", "get"]);
        Assert.Equal(ExitCodes.UsageError, missingArg.ExitCode);
        Assert.Empty(missingArg.Stdout);
        Assert.False(string.IsNullOrWhiteSpace(missingArg.Stderr));
    }

    [Fact]
    public async Task Subprocess_ExitCode1_MissingConfigKeyAndCorruptedConfigFile()
    {
        var missingKey = await RunHostProcessAsync(["config", "get", "missing:key"]);
        Assert.Equal(ExitCodes.RuntimeError, missingKey.ExitCode);
        Assert.Empty(missingKey.Stdout);
        Assert.Contains("missing:key", missingKey.Stderr, StringComparison.Ordinal);

        var corruptHome = Path.Combine(_tempHome, "corrupt-case");
        var cfgDir = Path.Combine(corruptHome, "config");
        Directory.CreateDirectory(cfgDir);
        var cfgFile = Path.Combine(cfgDir, "config.json");
        File.WriteAllText(cfgFile, "{ not valid json");

        var corruptRes = await RunHostProcessAsync(
            ["config", "list"],
            envOverride: new Dictionary<string, string?> { ["DOTRACK_HOME"] = corruptHome });

        Assert.Equal(ExitCodes.RuntimeError, corruptRes.ExitCode);
        Assert.Empty(corruptRes.Stdout);
        Assert.Contains("config.json", corruptRes.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Subprocess_JsonOutputPurity_RemainsParseableJsonUnderVerboseFlag()
    {
        foreach (var args in new[]
        {
            new[] { "version", "--output", "json", "--verbose" },
            new[] { "config", "list", "--output", "json", "--verbose" },
            new[] { "config", "path", "--output", "json", "--verbose" },
        })
        {
            var result = await RunHostProcessAsync(args);
            Assert.Equal(ExitCodes.Success, result.ExitCode);

            // Must parse strictly as valid JSON with zero log contamination on stdout
            using var doc = JsonDocument.Parse(result.Stdout);
            Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        }
    }

    [Fact]
    public async Task Subprocess_NoPluginFlagAndEnvVar_SucceedCleanly()
    {
        var cliRes = await RunHostProcessAsync(["version", "--no-plugin", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, cliRes.ExitCode);
        using (var doc = JsonDocument.Parse(cliRes.Stdout))
        {
            Assert.Equal("dotrack", doc.RootElement.GetProperty("commandName").GetString());
        }

        var envRes = await RunHostProcessAsync(
            ["version", "--output", "json"],
            envOverride: new Dictionary<string, string?>
            {
                ["DOTRACK_HOME"] = _tempHome,
                ["DOTRACK_NO_PLUGIN"] = "1",
            });
        Assert.Equal(ExitCodes.Success, envRes.ExitCode);
        using (var doc = JsonDocument.Parse(envRes.Stdout))
        {
            Assert.Equal("dotrack", doc.RootElement.GetProperty("commandName").GetString());
        }
    }

    private async Task<ProcessResult> RunHostProcessAsync(
        IReadOnlyList<string> args,
        Dictionary<string, string?>? envOverride = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        psi.ArgumentList.Add(_hostAssemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // Isolate DOTRACK_* environment variables so ambient host state never leaks into E2E runs.
        foreach (var key in psi.Environment.Keys.Where(static k => k.StartsWith("DOTRACK_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            psi.Environment.Remove(key);
        }

        psi.Environment["DOTRACK_HOME"] = _tempHome;
        if (envOverride is not null)
        {
            foreach (var (key, value) in envOverride)
            {
                if (value is null)
                {
                    psi.Environment.Remove(key);
                }
                else
                {
                    psi.Environment[key] = value;
                }
            }
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start dotnet subprocess.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        return new ProcessResult(process.ExitCode, stdout, stderr);
    }

    private sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);
}
