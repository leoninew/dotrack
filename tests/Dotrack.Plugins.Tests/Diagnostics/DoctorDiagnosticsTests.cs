using System.Net;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Core.Configuration;
using Dotrack.Core.Hosting;
using Dotrack.Plugins.Commands;
using Dotrack.Plugins.Diagnostics;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Loading;
using Dotrack.Plugins.NuGet;
using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Sources;
using Dotrack.Plugins.Tests.NuGet;
using Dotrack.Plugins.Tests.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dotrack.Plugins.Tests.Diagnostics;

public sealed class DoctorDiagnosticsTests(SdkLocalFeedFixture sdkFixture)
    : IClassFixture<SdkLocalFeedFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t10-diag-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }
    }

    [Fact]
    public async Task DoctorCommand_HealthyEnvironment_PassesAndStrictModeEscalatesPosixPermissionWarn()
    {
        var homeDir = Path.Combine(_tempRoot, "perm-home");
        Directory.CreateDirectory(homeDir);
        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: homeDir);

        // Create credentials.json to trigger POSIX 0600 check via fake permission provider
        Directory.CreateDirectory(paths.ConfigDirectory);
        var credFile = CrossPlatformCredentialStore.GetFilePath(paths);
        await File.WriteAllTextAsync(credFile, "{\"schemaVersion\":1,\"entries\":{}}");

        var permProvider = new FakePosixPermissionProvider
        {
            ReportOverlyPermissive = true,
            ModeDescription = "0644",
        };

        // Non-strict mode: Warn still returns ExitCodes.Success (0)
        var nonStrict = await RunDoctorHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"], permProvider);
        Assert.Equal(ExitCodes.Success, nonStrict.ExitCode);
        using (var doc = JsonDocument.Parse(nonStrict.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("healthy").GetBoolean());
            Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("warn").GetInt32());
            Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("fail").GetInt32());
            var permCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
                .Single(e => e.GetProperty("name").GetString() == "credentials.permissions");
            Assert.Equal("warn", permCheck.GetProperty("status").GetString());
            Assert.Contains("chmod 600", permCheck.GetProperty("remediation").GetString(), StringComparison.Ordinal);
        }

        // Strict mode: Warn escalates exit code to ExitCodes.RuntimeError (1)
        var strict = await RunDoctorHostAsync(homeDir, ["doctor", "--skip-network", "--strict", "--output", "json"], permProvider);
        Assert.Equal(ExitCodes.RuntimeError, strict.ExitCode);
        using (var doc = JsonDocument.Parse(strict.Stdout))
        {
            Assert.False(doc.RootElement.GetProperty("healthy").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("strict").GetBoolean());
        }

        // Default timeout is generous enough for cold public NuGet probes (15s)
        Assert.Equal(15, DoctorRunOptions.DefaultTimeoutSeconds);
        Assert.Equal(15, new DoctorRunOptions().TimeoutSeconds);

        // Invalid --timeout returns ExitCodes.UsageError (2)
        var badTimeout = await RunDoctorHostAsync(homeDir, ["doctor", "--timeout", "0"], permProvider);
        Assert.Equal(ExitCodes.UsageError, badTimeout.ExitCode);
    }

    [Fact]
    public async Task DoctorCommand_CorruptConfigAndProfileJson_StillProducesStructuredJsonAndFails_WhileOtherCommandsFastFail()
    {
        var homeDir = Path.Combine(_tempRoot, "corrupt-cfg-home");
        var configDir = Path.Combine(homeDir, "config");
        var profilesDir = Path.Combine(configDir, "profiles");
        Directory.CreateDirectory(profilesDir);

        await File.WriteAllTextAsync(Path.Combine(configDir, "config.json"), "{ invalid json ");
        await File.WriteAllTextAsync(Path.Combine(profilesDir, "prod.json"), "[1, 2, 3]");

        // 1. doctor --output json --profile prod tolerates corrupt config during bootstrap and emits clean JSON + exit 1
        var doctorRes = await RunDoctorHostAsync(
            homeDir,
            ["doctor", "--skip-network", "--profile", "prod", "--output", "json"]);
        Assert.Equal(ExitCodes.RuntimeError, doctorRes.ExitCode);
        using (var doc = JsonDocument.Parse(doctorRes.Stdout))
        {
            var checks = doc.RootElement.GetProperty("checks").EnumerateArray().ToArray();
            var baseCheck = checks.Single(e => e.GetProperty("name").GetString() == "config.base");
            var profileCheck = checks.Single(e => e.GetProperty("name").GetString() == "config.profile");
            Assert.Equal("fail", baseCheck.GetProperty("status").GetString());
            Assert.Equal("fail", profileCheck.GetProperty("status").GetString());
        }

        // 2. Valid config.json pointing to activeProfile='staging' whose profile file is corrupt (without --profile flag)
        await File.WriteAllTextAsync(Path.Combine(configDir, "config.json"), "{\"activeProfile\":\"staging\"}");
        await File.WriteAllTextAsync(Path.Combine(profilesDir, "staging.json"), "{ invalid staging ");

        var stagingCorruptRes = await RunDoctorHostAsync(
            homeDir,
            ["doctor", "--skip-network", "--output", "json"]);
        Assert.Equal(ExitCodes.RuntimeError, stagingCorruptRes.ExitCode);
        using (var doc = JsonDocument.Parse(stagingCorruptRes.Stdout))
        {
            var checks = doc.RootElement.GetProperty("checks").EnumerateArray().ToArray();
            var baseCheck = checks.Single(e => e.GetProperty("name").GetString() == "config.base");
            var profileCheck = checks.Single(e => e.GetProperty("name").GetString() == "config.profile");
            Assert.Equal("pass", baseCheck.GetProperty("status").GetString());
            Assert.Equal("fail", profileCheck.GetProperty("status").GetString());
            Assert.Contains("staging", profileCheck.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        }

        // 3. Non-doctor command (config list) still fails fast with exit code 1 and stderr diagnostic
        var configListRes = await RunDoctorHostAsync(homeDir, ["config", "list"]);
        Assert.Equal(ExitCodes.RuntimeError, configListRes.ExitCode);
        Assert.NotEmpty(configListRes.Stderr);
    }

    [Fact]
    public async Task SourcesDoctorCheck_CoversReachable200_Auth401ZeroLeakage_Timeout_SkipNetwork_AndLocalDir()
    {
        const string secretPat = "DOCTOR_SUPER_SECRET_PAT_DO_NOT_LEAK_777";
        var homeDir = Path.Combine(_tempRoot, "sources-home");
        var localFeedDir = Path.Combine(_tempRoot, "existing-local-feed");
        Directory.CreateDirectory(homeDir);
        Directory.CreateDirectory(localFeedDir);

        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: homeDir);
        var host = new TestHostMetadata("Dotrack", "dotrack", "DOTRACK_", "0.1.0");
        var sourceStore = new PluginSourceStore();

        await using var okServer = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBearer(secretPat));
        await using var authFailServer = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBasic("ci", "different-good-secret", wrongSecretStatusCode: 401));

        // Seed sources.json: disable nuget.org, add ok-http, auth-fail-http, existing-local, missing-local
        sourceStore.SetEnabled(paths, "nuget.org", enabled: false);
        sourceStore.Add(paths, new PluginSourceEntry
        {
            Name = "ok-http",
            Url = okServer.ServiceIndexUrl,
            AuthType = PluginSourceAuthType.Bearer,
            SecretRef = "env:OK_BEARER_TOKEN",
        });
        sourceStore.Add(paths, new PluginSourceEntry
        {
            Name = "auth-fail-http",
            Url = authFailServer.ServiceIndexUrl,
            AuthType = PluginSourceAuthType.Basic,
            Username = "ci",
            SecretRef = "env:BAD_BASIC_PAT",
        });
        sourceStore.Add(paths, new PluginSourceEntry
        {
            Name = "ok-local",
            Url = localFeedDir,
        });
        sourceStore.Add(paths, new PluginSourceEntry
        {
            Name = "missing-local",
            Url = Path.Combine(_tempRoot, "does-not-exist-feed"),
        });

        var check = new SourcesDoctorCheck(sourceStore);
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["OK_BEARER_TOKEN"] = secretPat,
            ["BAD_BASIC_PAT"] = secretPat,
        };
        string? EnvLookup(string k) => env.TryGetValue(k, out var v) ? v : null;

        // 1. Live network probe
        var liveResults = await check.RunAsync(new DoctorContext
        {
            Paths = paths,
            Host = host,
            Options = new DoctorRunOptions { TimeoutSeconds = 10 },
            GetEnvironmentVariable = EnvLookup,
        });

        Assert.Equal(DoctorCheckStatus.Pass, liveResults.Single(r => r.Name == "source.ok-http").Status);
        var authFail = liveResults.Single(r => r.Name == "source.auth-fail-http");
        Assert.Equal(DoctorCheckStatus.Fail, authFail.Status);
        Assert.Contains("401", authFail.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPat, authFail.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPat, authFail.Remediation ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(DoctorCheckStatus.Pass, liveResults.Single(r => r.Name == "source.ok-local").Status);
        Assert.Equal(DoctorCheckStatus.Fail, liveResults.Single(r => r.Name == "source.missing-local").Status);

        // 2. --skip-network skips HTTP probes cleanly
        var skipResults = await check.RunAsync(new DoctorContext
        {
            Paths = paths,
            Host = host,
            Options = new DoctorRunOptions { SkipNetwork = true },
            GetEnvironmentVariable = EnvLookup,
        });
        Assert.Equal(DoctorCheckStatus.Pass, skipResults.Single(r => r.Name == "source.ok-http").Status);
        Assert.Equal(DoctorCheckStatus.Pass, skipResults.Single(r => r.Name == "source.auth-fail-http").Status);

        // 3. Timeout handling with delayed inner handler (1s timeout triggers cleanly without hanging)
        using var slowHandler = new DelayedHttpMessageHandler(Timeout.InfiniteTimeSpan);
        var timeoutResults = await check.RunAsync(new DoctorContext
        {
            Paths = paths,
            Host = host,
            Options = new DoctorRunOptions { TimeoutSeconds = 1 },
            GetEnvironmentVariable = EnvLookup,
            InnerHttpMessageHandler = slowHandler,
        });
        var timedOut = timeoutResults.Single(r => r.Name == "source.ok-http");
        Assert.Equal(DoctorCheckStatus.Fail, timedOut.Status);
        Assert.Contains("timed out", timedOut.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PluginsAndIndexDoctorChecks_VerifyIntegrityDriftDegraded_WithZeroAlcLoaded()
    {
        var pack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(pack.ExitCode == 0, pack.CombinedOutput);

        var homeDir = Path.Combine(_tempRoot, "plugins-home");
        Directory.CreateDirectory(homeDir);
        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: homeDir);
        var host = new TestHostMetadata("Dotrack", "dotrack", "DOTRACK_", "0.1.0");
        var registryStore = new PluginRegistryStore();
        var localManager = new LocalPluginManager(registryStore);

        var installed = localManager.InstallFromPackage(paths, host, pack.NupkgPath);

        var runtime = new IsolatedPluginRuntime(registryStore);

        var healthyRun = await RunDoctorHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"], pluginRuntime: runtime);
        Assert.Equal(ExitCodes.Success, healthyRun.ExitCode);
        Assert.Empty(runtime.LoadedPluginIds);
        AssertNoPluginAlcLoadedFrom(homeDir);

        // 1. Tamper installed DLL -> SHA-256 integrity failure detected without loading any ALC
        var dllPath = Directory.GetFiles(installed.Entry.InstallPath, "BasicTestPlugin.dll", SearchOption.AllDirectories).First();
        var bytes = await File.ReadAllBytesAsync(dllPath);
        bytes[^1] ^= 0xAA;
        await File.WriteAllBytesAsync(dllPath, bytes);

        var tamperedRun = await RunDoctorHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"], pluginRuntime: runtime);
        Assert.Equal(ExitCodes.RuntimeError, tamperedRun.ExitCode);
        Assert.Empty(runtime.LoadedPluginIds);
        AssertNoPluginAlcLoadedFrom(homeDir);
        using (var doc = JsonDocument.Parse(tamperedRun.Stdout))
        {
            var pluginCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
                .Single(e => e.GetProperty("name").GetString() == "plugin.Dotrack.TestPlugins.Basic");
            Assert.Equal("fail", pluginCheck.GetProperty("status").GetString());
            Assert.Contains("SHA-256", pluginCheck.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        }

        // 2. Mark plugin degraded + corrupt command-index.json with orphan route -> both detected cleanly
        registryStore.MarkDegraded(paths, installed.Entry.Id, "Simulated initialization failure");
        var indexPath = PluginDirectoryLayout.GetCommandIndexFilePath(paths);
        await File.WriteAllTextAsync(
            indexPath,
            """
            {
              "schemaVersion": 1,
              "commands": [
                { "name": "ghost-cmd", "pluginId": "Dotrack.Ghost", "aliases": [] }
              ]
            }
            """);

        var degradedAndDrifted = await RunDoctorHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"], pluginRuntime: runtime);
        Assert.Equal(ExitCodes.RuntimeError, degradedAndDrifted.ExitCode);
        using (var doc = JsonDocument.Parse(degradedAndDrifted.Stdout))
        {
            var checks = doc.RootElement.GetProperty("checks").EnumerateArray().ToArray();
            var summary = checks.Single(e => e.GetProperty("name").GetString() == "plugins.degraded-summary");
            Assert.Equal("fail", summary.GetProperty("status").GetString());
            Assert.Contains("Dotrack.TestPlugins.Basic", summary.GetProperty("message").GetString(), StringComparison.Ordinal);

            var indexCheck = checks.Single(e => e.GetProperty("name").GetString() == "command-index.consistency");
            Assert.Equal("fail", indexCheck.GetProperty("status").GetString());
            Assert.Contains("orphan route 'ghost-cmd'", indexCheck.GetProperty("message").GetString(), StringComparison.Ordinal);
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunDoctorHostAsync(
        string homeDir,
        string[] args,
        IFilePermissionProvider? permissionProvider = null,
        IsolatedPluginRuntime? pluginRuntime = null)
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTRACK_HOME"] = homeDir,
        };
        string? EnvLookup(string key) => env.TryGetValue(key, out var val) ? val : null;

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader(string.Empty);

        var registryStore = new PluginRegistryStore();
        var sourceStore = new PluginSourceStore();
        var credStore = new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, permissionProvider, simulateWindows: false);
        var nuGetConfigReader = new NuGetConfigSourceReader();
        var credResolver = new SourceCredentialResolver(credStore, nuGetConfigReader);
        var repoFactory = new AuthenticatedSourceRepositoryFactory(credResolver);
        var runner = new DoctorRunner(DoctorRunner.CreateDefaultChecks(
            permissionProvider,
            sourceStore,
            nuGetConfigReader,
            repoFactory,
            registryStore));

        var builder = new DotrackHostBuilder()
            .UseApplicationName("Dotrack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            .UseVersion("0.1.0")
            .UseEnvironmentVariables(env)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton(registryStore);
                services.AddSingleton(sourceStore);
                services.AddSingleton(runner);
                services.AddSingleton<ISourceInputProvider>(new TestSourceInputProvider(stdin, EnvLookup));
            })
            .ConfigureCommands(commands =>
            {
                commands.AddCommand<DoctorCommand>();
            });

        if (pluginRuntime is not null)
        {
            builder.AddPluginBootstrapHook(ctx =>
            {
                pluginRuntime.Initialize(new PluginInitializationContext(
                    ctx.Host,
                    ctx.Paths,
                    ctx.Configuration,
                    ctx.Services,
                    new PluginHostOptions(),
                    ctx.StandardError,
                    ctx.Stage0.FirstCommandToken,
                    _ => { }));
            });
        }

        var exitCode = await builder.RunAsync(args).ConfigureAwait(false);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private static void AssertNoPluginAlcLoadedFrom(string homeDir)
    {
        var fullHome = Path.GetFullPath(homeDir);
        var normalizedRoot = fullHome.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var uniqueParentSegment = Path.GetFileName(Path.GetDirectoryName(fullHome) ?? string.Empty);

        Assert.DoesNotContain(
            AssemblyLoadContext.All.OfType<PluginLoadContext>(),
            alc =>
            {
                var fullAssemblyPath = Path.GetFullPath(alc.PluginAssemblyPath);
                if (fullAssemblyPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(uniqueParentSegment) &&
                     fullAssemblyPath.Contains(uniqueParentSegment, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                return alc.Assemblies.Any(a =>
                    !string.IsNullOrEmpty(a.Location) &&
                    (Path.GetFullPath(a.Location).StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                     (!string.IsNullOrEmpty(uniqueParentSegment) &&
                      a.Location.Contains(uniqueParentSegment, StringComparison.OrdinalIgnoreCase))));
            });
    }

    private sealed class DelayedHttpMessageHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class FakePosixPermissionProvider : IFilePermissionProvider
    {
        public bool SupportsPosixModes => true;
        public bool ReportOverlyPermissive { get; set; }
        public string? ModeDescription { get; set; }

        public void SetOwnerReadWriteOnly(string filePath)
        {
        }

        public bool HasOverlyPermissiveMode(string filePath, out string? modeDescription)
        {
            modeDescription = ReportOverlyPermissive ? ModeDescription : null;
            return ReportOverlyPermissive;
        }
    }

    private sealed class TestSourceInputProvider(TextReader stdin, Func<string, string?> envLookup) : ISourceInputProvider
    {
        public TextReader StandardInput { get; } = stdin;
        public string? GetEnvironmentVariable(string name) => envLookup(name);
    }

    private sealed class TestHostMetadata(
        string applicationName,
        string commandName,
        string environmentVariablePrefix,
        string version) : IHostMetadata
    {
        public string ApplicationName { get; } = applicationName;
        public string CommandName { get; } = commandName;
        public string EnvironmentVariablePrefix { get; } = environmentVariablePrefix;
        public string Version { get; } = version;
        public HostApiVersion HostApiVersion { get; } = HostApiVersion.Current;
    }
}
