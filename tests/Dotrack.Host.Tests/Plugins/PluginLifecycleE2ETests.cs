using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Xunit;

namespace Dotrack.Host.Tests.Plugins;

public sealed class PluginLifecycleE2ETests(HostPluginPackageFixture fixture) : IClassFixture<HostPluginPackageFixture>, IDisposable
{
    private readonly string _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-m2-e2e-{Guid.NewGuid():N}");
    private readonly string _hostAssemblyPath = Path.Combine(AppContext.BaseDirectory, "Dotrack.Host.dll");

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

    [Fact]
    public async Task OfflineInstallRefitExecutionListInfoDisableEnableAndNoPluginRecovery_WorkEndToEnd()
    {
        Directory.CreateDirectory(_tempHome);

        // 1. Offline install BasicTestPlugin & RefitAndConflictPlugin
        var installBasic = await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath, "--output", "json"]);
        Assert.True(installBasic.ExitCode == ExitCodes.Success, $"install basic failed:\n{installBasic.Stderr}\n{installBasic.Stdout}");
        using (var doc = JsonDocument.Parse(installBasic.Stdout))
        {
            Assert.Equal("Dotrack.TestPlugins.Basic", doc.RootElement.GetProperty("id").GetString());
        }

        var installRefit = await RunHostAsync(["plugin", "install", fixture.RefitNupkgPath, "--output", "json"]);
        Assert.True(installRefit.ExitCode == ExitCodes.Success, $"install refit failed:\n{installRefit.Stderr}\n{installRefit.Stdout}");

        // 2. Execute BasicTestPlugin top-level command, subcommand, and RefitAndConflictPlugin in real subprocesses
        var hello = await RunHostAsync(["hello", "--name", "World", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, hello.ExitCode);
        Assert.Empty(hello.Stderr);
        using (var doc = JsonDocument.Parse(hello.Stdout))
        {
            Assert.Equal("Hello, World!", doc.RootElement.GetProperty("message").GetString());
        }

        var helloSub = await RunHostAsync(["hello", "sub"]);
        Assert.Equal(ExitCodes.Success, helloSub.ExitCode);
        Assert.Equal("hello-sub", helloSub.Stdout.Trim());

        var refit = await RunHostAsync(["refit-echo", "e2e-ok", "--output", "json", "--verbose"]);
        Assert.Equal(ExitCodes.Success, refit.ExitCode);
        using (var doc = JsonDocument.Parse(refit.Stdout))
        {
            Assert.Equal("echo:/echo/e2e-ok", doc.RootElement.GetProperty("echoed").GetString());
        }

        // 3. plugin list / info / disable / enable
        var list = await RunHostAsync(["plugin", "list", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, list.ExitCode);
        using (var doc = JsonDocument.Parse(list.Stdout))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("count").GetInt32());
        }

        var info = await RunHostAsync(["plugin", "info", "Dotrack.TestPlugins.Basic", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, info.ExitCode);
        using (var doc = JsonDocument.Parse(info.Stdout))
        {
            Assert.Equal("Dotrack.TestPlugins.Basic", doc.RootElement.GetProperty("id").GetString());
            Assert.Equal("healthy", doc.RootElement.GetProperty("status").GetString());
        }

        var disable = await RunHostAsync(["plugin", "disable", "Dotrack.TestPlugins.Basic"]);
        Assert.Equal(ExitCodes.Success, disable.ExitCode);

        var helloWhileDisabled = await RunHostAsync(["hello"]);
        Assert.Equal(ExitCodes.UsageError, helloWhileDisabled.ExitCode);

        var enable = await RunHostAsync(["plugin", "enable", "Dotrack.TestPlugins.Basic"]);
        Assert.Equal(ExitCodes.Success, enable.ExitCode);

        var helloAfterEnable = await RunHostAsync(["hello", "-n", "Back"]);
        Assert.Equal(ExitCodes.Success, helloAfterEnable.ExitCode);
        Assert.Equal("Hello, Back!", helloAfterEnable.Stdout.Trim());

        // 4. --no-plugin and DOTRACK_NO_PLUGIN=1 keep built-in `plugin list` working for recovery!
        var noPluginList = await RunHostAsync(["--no-plugin", "plugin", "list", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, noPluginList.ExitCode);
        using (var doc = JsonDocument.Parse(noPluginList.Stdout))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("count").GetInt32());
        }

        var envNoPluginList = await RunHostAsync(
            ["plugin", "list", "--output", "json"],
            extraEnv: new Dictionary<string, string?> { ["DOTRACK_NO_PLUGIN"] = "1" });
        Assert.Equal(ExitCodes.Success, envNoPluginList.ExitCode);
    }

    [Fact]
    public async Task LinkUnlink_ExecutesLocalBuildOutputAndPreservesDeveloperDirectory()
    {
        Directory.CreateDirectory(_tempHome);

        var tfm =
#if NET10_0_OR_GREATER
            "net10.0";
#else
            "net8.0";
#endif
        var localBuildDir = Path.Combine(fixture.BasicProjectDirectory, "bin", "Release", tfm);
        Assert.True(Directory.Exists(localBuildDir), $"Expected built output at '{localBuildDir}'.");

        var linkRes = await RunHostAsync(["plugin", "link", localBuildDir, "--output", "json"]);
        Assert.True(linkRes.ExitCode == ExitCodes.Success, $"plugin link failed:\n{linkRes.Stderr}\n{linkRes.Stdout}");
        using (var doc = JsonDocument.Parse(linkRes.Stdout))
        {
            Assert.Equal("linked", doc.RootElement.GetProperty("installKind").GetString());
        }

        var helloRes = await RunHostAsync(["hello", "--name", "LinkedDev"]);
        Assert.Equal(ExitCodes.Success, helloRes.ExitCode);
        Assert.Equal("Hello, LinkedDev!", helloRes.Stdout.Trim());

        var unlinkRes = await RunHostAsync(["plugin", "unlink", "Dotrack.TestPlugins.Basic", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, unlinkRes.ExitCode);
        Assert.True(Directory.Exists(localBuildDir), "plugin unlink must not delete the developer build directory.");

        var helloAfterUnlink = await RunHostAsync(["hello"]);
        Assert.Equal(ExitCodes.UsageError, helloAfterUnlink.ExitCode);
    }

    [Fact]
    public async Task FaultAndCrossTfmLoop_RejectsIncompatibleDegradesBrokenAndAllowsCleanUninstall()
    {
        Directory.CreateDirectory(_tempHome);

        // 1. IncompatibleApiPlugin rejected at install time, zero registry residue
        var incompatRes = await RunHostAsync(["plugin", "install", fixture.IncompatibleNupkgPath]);
        Assert.Equal(ExitCodes.RuntimeError, incompatRes.ExitCode);
        Assert.Contains("hostApiVersion", incompatRes.Stderr, StringComparison.OrdinalIgnoreCase);

        var listAfterIncompat = await RunHostAsync(["plugin", "list", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, listAfterIncompat.ExitCode);
        using (var doc = JsonDocument.Parse(listAfterIncompat.Stdout))
        {
            Assert.Equal(0, doc.RootElement.GetProperty("count").GetInt32());
        }

        // 2. Install healthy BasicTestPlugin + BrokenInitPlugin -> invoke broken -> degrades without hurting host or Basic
        Assert.Equal(ExitCodes.Success, (await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath])).ExitCode);
        Assert.Equal(ExitCodes.Success, (await RunHostAsync(["plugin", "install", fixture.BrokenInitNupkgPath])).ExitCode);

        var brokenRun = await RunHostAsync(["broken"]);
        Assert.Equal(ExitCodes.RuntimeError, brokenRun.ExitCode);
        Assert.Contains("Simulated plugin initialization crash", brokenRun.Stderr, StringComparison.Ordinal);

        var listAfterCrash = await RunHostAsync(["plugin", "list", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, listAfterCrash.ExitCode);
        using (var doc = JsonDocument.Parse(listAfterCrash.Stdout))
        {
            var plugins = doc.RootElement.GetProperty("plugins").EnumerateArray().ToArray();
            var brokenEntry = Assert.Single(plugins, static p => p.GetProperty("id").GetString() == "Dotrack.TestPlugins.BrokenInit");
            Assert.Equal("degraded", brokenEntry.GetProperty("status").GetString());
        }

        // Healthy plugin, version, and --no-plugin uninstall of degraded plugin all succeed!
        Assert.Equal(ExitCodes.Success, (await RunHostAsync(["version"])).ExitCode);
        Assert.Equal(ExitCodes.Success, (await RunHostAsync(["hello", "-n", "Healthy"])).ExitCode);

        var uninstallBroken = await RunHostAsync(["--no-plugin", "plugin", "uninstall", "Dotrack.TestPlugins.BrokenInit"]);
        Assert.Equal(ExitCodes.Success, uninstallBroken.ExitCode);

        // 3. Cross-TFM: Net8Only succeeds on BOTH net8.0 and net10.0; Net10Only succeeds on net10.0 and rejected on net8.0!
        var installNet8 = await RunHostAsync(["plugin", "install", fixture.Net8OnlyNupkgPath]);
        Assert.True(installNet8.ExitCode == ExitCodes.Success, installNet8.Stderr);
        var runNet8 = await RunHostAsync(["net8-only"]);
        Assert.Equal(ExitCodes.Success, runNet8.ExitCode);
        Assert.Equal("net8-only-ok", runNet8.Stdout.Trim());

        var installNet10 = await RunHostAsync(["plugin", "install", fixture.Net10OnlyNupkgPath]);
#if NET10_0_OR_GREATER
        Assert.True(installNet10.ExitCode == ExitCodes.Success, installNet10.Stderr);
        var runNet10 = await RunHostAsync(["net10-only"]);
        Assert.Equal(ExitCodes.Success, runNet10.ExitCode);
        Assert.Equal("net10-only-ok", runNet10.Stdout.Trim());
#else
        Assert.Equal(ExitCodes.RuntimeError, installNet10.ExitCode);
        Assert.Contains(".NET 10", installNet10.Stderr, StringComparison.Ordinal);
#endif
    }

    [Fact]
    public async Task IsolatedPlugin_RawBinaryStreams_PassThroughStdinToStdoutAndStderrLosslessly()
    {
        Directory.CreateDirectory(_tempHome);

        var installBasic = await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath]);
        Assert.True(installBasic.ExitCode == ExitCodes.Success, installBasic.Stderr);

        // Includes NUL bytes (\0), high-bit non-UTF-8 sequences (0x80, 0xC0, 0xFE, 0xFF), and raw CR/LF bytes.
        byte[] rawInput = [0x00, 0x01, 0x02, 0x7F, 0x80, 0xC0, 0xC1, 0xFE, 0xFF, 0x0D, 0x0A, 0x00, 0x42, 0x99, 0xFF];
        byte[] expectedStderr = [0xFA, 0x00, 0xFE, 0xFF, .. rawInput];

        var pipeRes = await RunHostRawAsync(
            ["hello", "pipe", "--also-stderr", "--require-redirected"],
            stdinBytes: rawInput);

        Assert.Equal(ExitCodes.Success, pipeRes.ExitCode);
        Assert.Equal(rawInput, pipeRes.StdoutBytes);
        Assert.Equal(expectedStderr, pipeRes.StderrBytes);
    }

    [Fact]
    public async Task IsolatedPlugin_DoubleDashPassthrough_ForwardsReservedHostFlagsVerbatim()
    {
        Directory.CreateDirectory(_tempHome);

        var installBasic = await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath]);
        Assert.True(installBasic.ExitCode == ExitCodes.Success, installBasic.Stderr);

        string[] forwarded =
        [
            "--help",
            "-h",
            "--version",
            "--output",
            "yaml",
            "--profile",
            "remote-prof",
            "--verbose",
            "--no-plugin",
            "--",
            "nested",
        ];

        var args = new List<string> { "hello", "forward", "--output", "json", "-t", "env-a", "--" };
        args.AddRange(forwarded);

        var res = await RunHostAsync(args);
        Assert.True(res.ExitCode == ExitCodes.Success, $"forward failed:\n{res.Stderr}\n{res.Stdout}");
        Assert.Empty(res.Stderr);

        using var doc = JsonDocument.Parse(res.Stdout);
        Assert.Equal("env-a", doc.RootElement.GetProperty("target").GetString());
        Assert.Equal("Json", doc.RootElement.GetProperty("format").GetString());
        Assert.Equal("default", doc.RootElement.GetProperty("activeProfile").GetString());
        Assert.False(doc.RootElement.GetProperty("isVerbose").GetBoolean());

        var tokens = doc.RootElement.GetProperty("tokens")
            .EnumerateArray()
            .Select(static e => e.GetString()!)
            .ToArray();
        Assert.Equal(forwarded, tokens);
    }

    [Fact]
    public async Task IsolatedPlugin_LoggingLevelAndCustomExitCodes_PropagateCleanly()
    {
        Directory.CreateDirectory(_tempHome);

        var installBasic = await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath]);
        Assert.True(installBasic.ExitCode == ExitCodes.Success, installBasic.Stderr);

        // 1. Default level (Warning) suppresses Information while stdout stays clean JSON.
        var defaultLogRes = await RunHostAsync(["hello", "log-exit", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, defaultLogRes.ExitCode);
        using (var doc = JsonDocument.Parse(defaultLogRes.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("exitCode").GetInt32());
        }

        Assert.DoesNotContain("plugin-info-log", defaultLogRes.Stderr, StringComparison.Ordinal);
        Assert.Contains("plugin-warn-log", defaultLogRes.Stderr, StringComparison.Ordinal);

        // 2. DOTRACK_LOGGING__LEVEL=Information routes plugin ILogger.LogInformation strictly to stderr; stdout JSON stays pure.
        var infoLogRes = await RunHostAsync(
            ["hello", "log-exit", "--output", "json"],
            extraEnv: new Dictionary<string, string?> { ["DOTRACK_LOGGING__LEVEL"] = "Information" });
        Assert.Equal(ExitCodes.Success, infoLogRes.ExitCode);
        using (var doc = JsonDocument.Parse(infoLogRes.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("exitCode").GetInt32());
        }

        Assert.Contains("plugin-info-log", infoLogRes.Stderr, StringComparison.Ordinal);
        Assert.Contains("plugin-warn-log", infoLogRes.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("plugin-debug-log", infoLogRes.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("plugin-trace-log", infoLogRes.Stderr, StringComparison.Ordinal);

        // 3. Arbitrary custom exit codes (42, 127, 255) propagate accurately to the OS process exit code.
        foreach (var expectedCode in new[] { 42, 127, 255 })
        {
            var exitRes = await RunHostAsync(["hello", "log-exit", "--exit-code", expectedCode.ToString()]);
            Assert.Equal(expectedCode, exitRes.ExitCode);
            Assert.Equal($"exit-code:{expectedCode}", exitRes.Stdout.Trim());
        }
    }

    [Fact]
    public async Task IsolatedPlugin_SecretStore_PersistsAcrossSubprocessesIsolatedFromCredentials()
    {
        Directory.CreateDirectory(_tempHome);

        var installBasic = await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath]);
        Assert.True(installBasic.ExitCode == ExitCodes.Success, installBasic.Stderr);

        const string scope = "plugin.e2e-scope";
        const string key = "relay-token";
        const string secretValue = "s3cr3t-cross-proc-value!";

        // 1. Subprocess #1 stores secret via context.Secrets (AllowClearTextFallback = true for cross-platform headless CI).
        var setRes = await RunHostAsync(
            ["hello", "secret", "set", "--scope", scope, "--key", key, "--value", secretValue, "--output", "json"]);
        Assert.True(setRes.ExitCode == ExitCodes.Success, $"secret set failed:\n{setRes.Stderr}\n{setRes.Stdout}");

        var expectedSecretFile = Path.Combine(_tempHome, "config", "secrets", $"{scope}.json");
        var hostCredentialsFile = Path.Combine(_tempHome, "config", "credentials.json");
        var hostConfigFile = Path.Combine(_tempHome, "config", "config.json");

        // On macOS with an unlocked login keychain, secrets are stored natively in Keychain without creating a plaintext file.
        if (!OperatingSystem.IsMacOS())
        {
            Assert.True(File.Exists(expectedSecretFile), $"Expected scoped secret file at '{expectedSecretFile}'.");
        }
        else if (File.Exists(expectedSecretFile))
        {
            Assert.Contains(key, await File.ReadAllTextAsync(expectedSecretFile), StringComparison.Ordinal);
        }

        Assert.False(File.Exists(hostCredentialsFile), "Plugin secrets must remain physically isolated from host credentials.json.");
        if (File.Exists(hostConfigFile))
        {
            Assert.DoesNotContain(secretValue, await File.ReadAllTextAsync(hostConfigFile), StringComparison.Ordinal);
        }

        // 2. Subprocess #2 reads the secret back cleanly.
        var getRes = await RunHostAsync(
            ["hello", "secret", "get", "--scope", scope, "--key", key, "--output", "json"]);
        Assert.True(getRes.ExitCode == ExitCodes.Success, $"secret get failed:\n{getRes.Stderr}\n{getRes.Stdout}");
        using (var doc = JsonDocument.Parse(getRes.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("found").GetBoolean());
            Assert.Equal(secretValue, doc.RootElement.GetProperty("value").GetString());
        }

        // 2b. A second isolated DOTRACK_HOME must NOT see secrets from the first home (verifies macOS Keychain isolation).
        var secondHome = Path.Combine(Path.GetTempPath(), $"dotrack-m2-e2e-iso-{Guid.NewGuid():N}");
        Directory.CreateDirectory(secondHome);
        try
        {
            var secondEnv = new Dictionary<string, string?> { ["DOTRACK_HOME"] = secondHome };
            var installSecond = await RunHostAsync(["plugin", "install", fixture.BasicNupkgPath], extraEnv: secondEnv);
            Assert.True(installSecond.ExitCode == ExitCodes.Success, installSecond.Stderr);

            var getOtherHome = await RunHostAsync(
                ["hello", "secret", "get", "--scope", scope, "--key", key, "--output", "json"],
                extraEnv: secondEnv);
            Assert.True(getOtherHome.ExitCode == ExitCodes.Success, $"isolated secret get failed:\n{getOtherHome.Stderr}\n{getOtherHome.Stdout}");
            using var doc = JsonDocument.Parse(getOtherHome.Stdout);
            Assert.False(doc.RootElement.GetProperty("found").GetBoolean());
        }
        finally
        {
            if (Directory.Exists(secondHome))
            {
                try
                {
                    Directory.Delete(secondHome, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup.
                }
            }
        }

        // 3. List & delete verify full cross-process CRUD lifecycle.
        var listRes = await RunHostAsync(["hello", "secret", "list", "--scope", scope, "--output", "json"]);
        Assert.Equal(ExitCodes.Success, listRes.ExitCode);
        using (var doc = JsonDocument.Parse(listRes.Stdout))
        {
            var keys = doc.RootElement.GetProperty("keys").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Equal([key], keys);
        }

        var delRes = await RunHostAsync(["hello", "secret", "delete", "--scope", scope, "--key", key, "--output", "json"]);
        Assert.Equal(ExitCodes.Success, delRes.ExitCode);
        using (var doc = JsonDocument.Parse(delRes.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("deleted").GetBoolean());
        }

        var getAfterDel = await RunHostAsync(["hello", "secret", "get", "--scope", scope, "--key", key, "--output", "json"]);
        Assert.Equal(ExitCodes.Success, getAfterDel.ExitCode);
        using (var doc = JsonDocument.Parse(getAfterDel.Stdout))
        {
            Assert.False(doc.RootElement.GetProperty("found").GetBoolean());
        }
    }

    private async Task<SubprocessResult> RunHostAsync(
        IReadOnlyList<string> args,
        Dictionary<string, string?>? extraEnv = null)
    {
        var psi = CreateHostStartInfo(args, extraEnv, redirectStandardInput: false);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start Dotrack.Host subprocess.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);

        return new SubprocessResult(
            process.ExitCode,
            await stdoutTask.ConfigureAwait(false),
            await stderrTask.ConfigureAwait(false));
    }

    private async Task<RawSubprocessResult> RunHostRawAsync(
        IReadOnlyList<string> args,
        byte[]? stdinBytes = null,
        Dictionary<string, string?>? extraEnv = null)
    {
        var psi = CreateHostStartInfo(args, extraEnv, redirectStandardInput: true);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start Dotrack.Host subprocess.");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var stdoutTask = ReadStreamBytesAsync(process.StandardOutput.BaseStream, cts.Token);
        var stderrTask = ReadStreamBytesAsync(process.StandardError.BaseStream, cts.Token);

        if (stdinBytes is { Length: > 0 })
        {
            await process.StandardInput.BaseStream.WriteAsync(stdinBytes, cts.Token).ConfigureAwait(false);
            await process.StandardInput.BaseStream.FlushAsync(cts.Token).ConfigureAwait(false);
        }

        process.StandardInput.Close();

        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);

        return new RawSubprocessResult(
            process.ExitCode,
            await stdoutTask.ConfigureAwait(false),
            await stderrTask.ConfigureAwait(false));
    }

    private ProcessStartInfo CreateHostStartInfo(
        IReadOnlyList<string> args,
        Dictionary<string, string?>? extraEnv,
        bool redirectStandardInput)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            RedirectStandardInput = redirectStandardInput,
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

        foreach (var key in psi.Environment.Keys.Where(static k => k.StartsWith("DOTRACK_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            psi.Environment.Remove(key);
        }

        psi.Environment["DOTRACK_HOME"] = _tempHome;
        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv)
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

        return psi;
    }

    private static async Task<byte[]> ReadStreamBytesAsync(Stream source, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private sealed record SubprocessResult(int ExitCode, string Stdout, string Stderr);

    private sealed record RawSubprocessResult(int ExitCode, byte[] StdoutBytes, byte[] StderrBytes);
}

public sealed class HostPluginPackageFixture : IAsyncLifetime
{
    private static readonly SemaphoreSlim SharedInitGate = new(1, 1);
    private static SharedHostPackages? s_shared;
    private static int s_processExitRegistered;

    private string _workspaceRoot = string.Empty;
    private string _nugetConfigPath = string.Empty;

    public string BasicProjectDirectory { get; private set; } = string.Empty;

    public string BasicNupkgPath { get; private set; } = string.Empty;

    public string RefitNupkgPath { get; private set; } = string.Empty;

    public string Net8OnlyNupkgPath { get; private set; } = string.Empty;

    public string Net10OnlyNupkgPath { get; private set; } = string.Empty;

    public string IncompatibleNupkgPath { get; private set; } = string.Empty;

    public string BrokenInitNupkgPath { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        await SharedInitGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (s_shared is null || !Directory.Exists(s_shared.WorkspaceRoot))
            {
                s_shared = await BuildSharedPackagesAsync().ConfigureAwait(false);
                RegisterProcessExitCleanup();
            }

            _workspaceRoot = s_shared.WorkspaceRoot;
            BasicProjectDirectory = s_shared.BasicProjectDirectory;
            BasicNupkgPath = s_shared.BasicNupkgPath;
            RefitNupkgPath = s_shared.RefitNupkgPath;
            Net8OnlyNupkgPath = s_shared.Net8OnlyNupkgPath;
            Net10OnlyNupkgPath = s_shared.Net10OnlyNupkgPath;
            IncompatibleNupkgPath = s_shared.IncompatibleNupkgPath;
            BrokenInitNupkgPath = s_shared.BrokenInitNupkgPath;
        }
        finally
        {
            SharedInitGate.Release();
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<SharedHostPackages> BuildSharedPackagesAsync()
    {
        _workspaceRoot = Path.Combine(Path.GetTempPath(), $"dotrack-host-e2e-pkgs-{Environment.ProcessId}-{Guid.NewGuid():N}");
        var baseVersion = new Dotrack.Core.Hosting.HostMetadata().Version.Split('-', '+')[0];
        var sdkVersion = $"{baseVersion}-e2e.{Guid.NewGuid():N}"[..20];
        var repoRoot = FindRepoRoot();
        var feedDir = Path.Combine(_workspaceRoot, "feed");
        var cacheDir = Path.Combine(_workspaceRoot, "nuget-cache");
        _nugetConfigPath = Path.Combine(_workspaceRoot, "NuGet.config");

        Directory.CreateDirectory(feedDir);
        Directory.CreateDirectory(cacheDir);

        var ambientCache = NuGet.Configuration.SettingsUtility.GetGlobalPackagesFolder(
            NuGet.Configuration.Settings.LoadDefaultSettings(repoRoot));

        var fallbackXml = Directory.Exists(ambientCache)
            ? $"  <fallbackPackageFolders>\n    <add key=\"AmbientCache\" value=\"{System.Security.SecurityElement.Escape(ambientCache)}\" />\n  </fallbackPackageFolders>"
            : string.Empty;

        var nugetConfig = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{System.Security.SecurityElement.Escape(cacheDir)}" />
              </config>
              <packageSources>
                <clear />
                <add key="LocalSdkFeed" value="{System.Security.SecurityElement.Escape(feedDir)}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            {fallbackXml}
            </configuration>
            """;
        await File.WriteAllTextAsync(_nugetConfigPath, nugetConfig, Encoding.UTF8).ConfigureAwait(false);

        var configuration =
#if DEBUG
            "Debug";
#else
            "Release";
#endif

        await using (await AcquirePackLockAsync().ConfigureAwait(false))
        {
            var absProj = Path.Combine(repoRoot, "src", "Dotrack.Abstractions", "Dotrack.Abstractions.csproj");
            var sdkProj = Path.Combine(repoRoot, "src", "Dotrack.Sdk", "Dotrack.Sdk.csproj");

            var packAbs = await RunDotnetAsync(
                ["pack", absProj, "-c", configuration, "--no-restore", "-o", feedDir, $"-p:PackageVersion={sdkVersion}", $"-p:Version={sdkVersion}", "-m:1", "-nr:false"],
                repoRoot).ConfigureAwait(false);
            if (packAbs.ExitCode != 0)
            {
                throw new InvalidOperationException($"Pack Abstractions failed:\n{packAbs.Output}");
            }

            var packSdk = await RunDotnetAsync(
                ["pack", sdkProj, "-c", configuration, "--no-restore", "-o", feedDir, $"-p:PackageVersion={sdkVersion}", $"-p:Version={sdkVersion}", "-m:1", "-nr:false"],
                repoRoot).ConfigureAwait(false);
            if (packSdk.ExitCode != 0)
            {
                throw new InvalidOperationException($"Pack Sdk failed:\n{packSdk.Output}");
            }
        }

        var rootBuildProps = Path.Combine(repoRoot, "Directory.Build.props");
        var rootPackagesProps = Path.Combine(repoRoot, "Directory.Packages.props");

        await File.WriteAllTextAsync(
            Path.Combine(_workspaceRoot, "Directory.Build.props"),
            $"""
            <Project>
              <Import Project="{System.Security.SecurityElement.Escape(rootBuildProps)}" />
              <PropertyGroup>
                <IncludeInternalsVisibleTo>false</IncludeInternalsVisibleTo>
                <IsPackable>true</IsPackable>
                <Authors>Dotrack Test Suite</Authors>
              </PropertyGroup>
            </Project>
            """,
            Encoding.UTF8).ConfigureAwait(false);

        await File.WriteAllTextAsync(
            Path.Combine(_workspaceRoot, "Directory.Packages.props"),
            $"""
            <Project>
              <Import Project="{System.Security.SecurityElement.Escape(rootPackagesProps)}" />
              <ItemGroup>
                <PackageVersion Include="Dotrack.Sdk" Version="{sdkVersion}" />
              </ItemGroup>
            </Project>
            """,
            Encoding.UTF8).ConfigureAwait(false);

        var (basicProjectDir, basicNupkg) = await PackPluginAsync(repoRoot, "BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg").ConfigureAwait(false);
        var (_, refitNupkg) = await PackPluginAsync(repoRoot, "RefitAndConflictPlugin", "Dotrack.TestPlugins.RefitAndConflict.1.2.0-beta.1.nupkg").ConfigureAwait(false);
        var (_, net8Nupkg) = await PackPluginAsync(repoRoot, "Net8OnlyTestPlugin", "Dotrack.TestPlugins.Net8Only.1.0.0.nupkg").ConfigureAwait(false);
        var (_, net10Nupkg) = await PackPluginAsync(repoRoot, "Net10OnlyTestPlugin", "Dotrack.TestPlugins.Net10Only.1.0.0.nupkg").ConfigureAwait(false);
        var (_, incompatNupkg) = await PackPluginAsync(repoRoot, "IncompatibleApiPlugin", "Dotrack.TestPlugins.IncompatibleApi.1.0.0.nupkg").ConfigureAwait(false);
        var (_, brokenInitNupkg) = await PackPluginAsync(repoRoot, "BrokenInitPlugin", "Dotrack.TestPlugins.BrokenInit.1.0.0.nupkg").ConfigureAwait(false);

        return new SharedHostPackages(
            _workspaceRoot,
            basicProjectDir,
            basicNupkg,
            refitNupkg,
            net8Nupkg,
            net10Nupkg,
            incompatNupkg,
            brokenInitNupkg);
    }

    private static void RegisterProcessExitCleanup()
    {
        if (Interlocked.Exchange(ref s_processExitRegistered, 1) != 0)
        {
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            var dir = s_shared?.WorkspaceRoot;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup on process exit.
                }
            }
        };
    }

    private sealed record SharedHostPackages(
        string WorkspaceRoot,
        string BasicProjectDirectory,
        string BasicNupkgPath,
        string RefitNupkgPath,
        string Net8OnlyNupkgPath,
        string Net10OnlyNupkgPath,
        string IncompatibleNupkgPath,
        string BrokenInitNupkgPath);

    private async Task<(string ProjectDir, string NupkgPath)> PackPluginAsync(
        string repoRoot,
        string folderName,
        string expectedNupkgName)
    {
        var sourceDir = Path.Combine(repoRoot, "tests", "TestPlugins", folderName);
        var copyDir = Path.Combine(_workspaceRoot, "plugins", folderName);
        var outDir = Path.Combine(_workspaceRoot, "packed", folderName);
        Directory.CreateDirectory(copyDir);
        Directory.CreateDirectory(outDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            File.Copy(file, Path.Combine(copyDir, Path.GetFileName(file)), overwrite: true);
        }

        var csproj = Path.Combine(copyDir, $"{folderName}.csproj");
        var res = await RunDotnetAsync(
            ["pack", csproj, "-c", "Release", "-o", outDir, "--configfile", _nugetConfigPath, "-m:1", "-nr:false"],
            copyDir).ConfigureAwait(false);

        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed to pack {folderName}:\n{res.Output}");
        }

        return (copyDir, Path.Combine(outDir, expectedNupkgName));
    }

    private static async Task<FileStream> AcquirePackLockAsync()
    {
        var lockPath = Path.Combine(Path.GetTempPath(), "dotrack-sdk-pack-fixture.lock");
        var deadline = DateTimeOffset.UtcNow.AddMinutes(4);

        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    private static async Task<(int ExitCode, string Output)> RunDotnetAsync(
        IReadOnlyList<string> args,
        string workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start dotnet process.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already exited.
            }

            throw new TimeoutException($"Timed out after 5 minutes running: dotnet {string.Join(' ', args)}", ex);
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, string.IsNullOrEmpty(stderr) ? stdout : $"{stdout}\n{stderr}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Dotrack.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Dotrack.sln.");
    }
}
