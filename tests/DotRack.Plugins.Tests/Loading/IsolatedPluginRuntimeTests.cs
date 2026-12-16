using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Plugins;
using DotRack.Core.Configuration;
using DotRack.Core.Hosting;
using DotRack.Plugins.Loading;
using DotRack.Plugins.Manifest;
using DotRack.Plugins.Registry;
using DotRack.Plugins.Tests.Sdk;
using Xunit;

namespace DotRack.Plugins.Tests.Loading;

public sealed class IsolatedPluginRuntimeTests(SdkLocalFeedFixture sdkFixture) : IClassFixture<SdkLocalFeedFixture>, IDisposable
{
    private readonly string _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-alc-tests-{Guid.NewGuid():N}");
    private readonly PluginRegistryStore _registryStore = new();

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
                // Loaded plugin DLLs on Windows may stay mapped until collectible ALCs are collected or process exits.
            }
        }
    }

    [Fact]
    public async Task LazyLoadingAndAlcIsolation_ZeroLoadOnBuiltInsAndSinglePluginActivationWithRefit()
    {
        var paths = CreateIsolatedHome("lazy-and-refit");

        // Pack & install BOTH BasicTestPlugin and RefitAndConflictPlugin into versioned isolated directories.
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "DotRack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);
        InstallUnpackedPlugin(paths, basicPack.NupkgPath);

        var refitPack = await sdkFixture.PackTestPluginAsync("RefitAndConflictPlugin", "DotRack.TestPlugins.RefitAndConflict.1.2.0-beta.1.nupkg");
        Assert.True(refitPack.ExitCode == 0, refitPack.CombinedOutput);
        InstallUnpackedPlugin(paths, refitPack.NupkgPath);

        // 1. Built-in commands (--help, version, config list) must load ZERO plugins!
        foreach (var builtInArgs in new[]
        {
            new[] { "--help" },
            new[] { "version" },
            new[] { "config", "list" },
        })
        {
            var runtime = new IsolatedPluginRuntime(_registryStore);
            var (code, stdout, stderr) = await RunWithRuntimeAsync(paths, runtime, builtInArgs);

            Assert.Equal(ExitCodes.Success, code);
            Assert.Empty(stderr);
            Assert.Empty(runtime.LoadedPluginIds);

            if (builtInArgs[0] == "--help")
            {
                Assert.Contains("hello", stdout, StringComparison.Ordinal);
                Assert.Contains("refit-echo", stdout, StringComparison.Ordinal);
            }
        }

        // 2. Invoking BasicTestPlugin ("hi" alias) loads ONLY BasicTestPlugin (NOT RefitAndConflictPlugin)!
        {
            var runtime = new IsolatedPluginRuntime(_registryStore);
            var (code, stdout, stderr) = await RunWithRuntimeAsync(
                paths,
                runtime,
                ["hi", "--name", "Alice", "--output", "json"],
                extraEnv: new Dictionary<string, string?> { ["DOTRACK_BASIC__PREFIX"] = "Welcome" });

            Assert.Equal(ExitCodes.Success, code);
            Assert.Empty(stderr);
            Assert.Equal(["DotRack.TestPlugins.Basic"], runtime.LoadedPluginIds);

            using var doc = JsonDocument.Parse(stdout);
            Assert.Equal("Welcome, Alice!", doc.RootElement.GetProperty("message").GetString());
            Assert.Equal("BasicTestPlugin", doc.RootElement.GetProperty("plugin").GetString());
        }

        // 3. Invoking RefitAndConflictPlugin loads ONLY RefitAndConflictPlugin inside its isolated ALC!
        {
            var runtime = new IsolatedPluginRuntime(_registryStore);
            var (code, stdout, stderr) = await RunWithRuntimeAsync(
                paths,
                runtime,
                ["refit-echo", "hello-refit", "--output", "json"]);

            Assert.Equal(ExitCodes.Success, code);
            Assert.Empty(stderr);
            Assert.Equal(["DotRack.TestPlugins.RefitAndConflict"], runtime.LoadedPluginIds);

            using var doc = JsonDocument.Parse(stdout);
            Assert.Equal("echo:/echo/hello-refit", doc.RootElement.GetProperty("echoed").GetString());
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("refitVersion").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("newtonsoftVersion").GetString()));

            // Verify ALC isolation: Refit & Newtonsoft.Json live inside PluginLoadContext (NOT Default ALC),
            // while DotRack.Abstractions resolves to the EXACT SAME host Assembly instance in Default ALC!
            var alc = runtime.GetLoadedContext("DotRack.TestPlugins.RefitAndConflict");
            Assert.NotNull(alc);

            var alcAssemblies = alc!.Assemblies.ToArray();
            var refitAsm = Assert.Single(alcAssemblies, static a => a.GetName().Name == "Refit");
            var newtonsoftAsm = Assert.Single(alcAssemblies, static a => a.GetName().Name == "Newtonsoft.Json");

            Assert.Same(alc, AssemblyLoadContext.GetLoadContext(refitAsm));
            Assert.Same(alc, AssemblyLoadContext.GetLoadContext(newtonsoftAsm));
            Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(refitAsm));

            // Shared contract identity: loading DotRack.Abstractions through plugin ALC returns host's exact Assembly
            var resolvedAbstractions = alc.LoadFromAssemblyName(new AssemblyName("DotRack.Abstractions"));
            Assert.Same(typeof(IDotRackPlugin).Assembly, resolvedAbstractions);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(resolvedAbstractions));
        }
    }

    [Fact]
    public async Task LinkedLocalDirectory_PassesIntegrityCheckSkippingWhitelistAndRunsNestedSubcommand()
    {
        var paths = CreateIsolatedHome("linked-plugin");

        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "DotRack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        var tfm = TargetFrameworkSelector.CurrentHostTargetFramework;
        var localBuildDir = Path.Combine(basicPack.ProjectDirectory, "bin", "Release", tfm);
        var localManifest = PluginManifestSerializer.LoadFromFile(Path.Combine(localBuildDir, PluginManifest.FileName));

        // Confirm local build directory actually has DotRack.Abstractions.dll sitting next to the plugin DLL,
        // proving both Linked integrity verification and ALC whitelist delegation handle local dirs cleanly.
        Assert.True(File.Exists(Path.Combine(localBuildDir, "DotRack.Abstractions.dll")));

        _registryStore.RegisterOrUpdatePlugin(paths, new PluginRegistryEntry
        {
            Id = localManifest.Id,
            Version = localManifest.Version,
            InstallKind = PluginInstallKind.Linked,
            InstallPath = localBuildDir,
            Enabled = true,
            Status = PluginStatus.Healthy,
            Commands = [.. localManifest.Commands],
        });

        var runtime = new IsolatedPluginRuntime(_registryStore);
        var (code, stdout, stderr) = await RunWithRuntimeAsync(paths, runtime, ["hello", "sub"]);

        Assert.Equal(ExitCodes.Success, code);
        Assert.Empty(stderr);
        Assert.Equal($"hello-sub{Environment.NewLine}", stdout);

        var alc = runtime.GetLoadedContext(localManifest.Id);
        Assert.NotNull(alc);
        Assert.Same(
            typeof(IDotRackPlugin).Assembly,
            alc!.LoadFromAssemblyName(new AssemblyName("DotRack.Abstractions")));
    }

    [Fact]
    public async Task CrossTfmSelection_Net10FallsBackToNet8AndNet8DegradesNet10OnlyPlugin()
    {
        var paths = CreateIsolatedHome("cross-tfm");

        var net8Pack = await sdkFixture.PackTestPluginAsync("Net8OnlyTestPlugin", "DotRack.TestPlugins.Net8Only.1.0.0.nupkg");
        Assert.True(net8Pack.ExitCode == 0, net8Pack.CombinedOutput);
        InstallUnpackedPlugin(paths, net8Pack.NupkgPath);

        var net10Pack = await sdkFixture.PackTestPluginAsync("Net10OnlyTestPlugin", "DotRack.TestPlugins.Net10Only.1.0.0.nupkg");
        Assert.True(net10Pack.ExitCode == 0, net10Pack.CombinedOutput);
        InstallUnpackedPlugin(paths, net10Pack.NupkgPath);

        // Both net8.0 and net10.0 hosts MUST load Net8OnlyTestPlugin cleanly!
        var rtNet8 = new IsolatedPluginRuntime(_registryStore);
        var (net8Code, net8Out, net8Err) = await RunWithRuntimeAsync(paths, rtNet8, ["net8-only"]);
        Assert.Equal(ExitCodes.Success, net8Code);
        Assert.Empty(net8Err);
        Assert.Equal($"net8-only-ok{Environment.NewLine}", net8Out);

        // Net10OnlyTestPlugin: succeeds on net10.0 host, degrades with clear .NET 10 message on net8.0 host!
        var rtNet10 = new IsolatedPluginRuntime(_registryStore);
        var (net10Code, net10Out, net10Err) = await RunWithRuntimeAsync(paths, rtNet10, ["net10-only"]);

#if NET10_0_OR_GREATER
        Assert.Equal(ExitCodes.Success, net10Code);
        Assert.Empty(net10Err);
        Assert.Equal($"net10-only-ok{Environment.NewLine}", net10Out);
#else
        Assert.Equal(ExitCodes.RuntimeError, net10Code);
        Assert.Empty(net10Out);
        Assert.Contains(".NET 10", net10Err, StringComparison.Ordinal);
        Assert.Empty(rtNet10.LoadedPluginIds);

        var entry = _registryStore.LoadRegistry(paths).Plugins.Single(p => p.Id == "DotRack.TestPlugins.Net10Only");
        Assert.Equal(PluginStatus.Degraded, entry.Status);
        Assert.Contains(".NET 10", entry.DegradedReason, StringComparison.Ordinal);
#endif
    }

    [Fact]
    public async Task FaultIsolation_IncompatibleApiBrokenInitTamperedAndCorruptPluginsDegradeWithoutBreakingHostOrHealthyPlugins()
    {
        var paths = CreateIsolatedHome("degraded-isolation");

        // Install a healthy plugin alongside 4 faulty scenarios
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "DotRack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);
        InstallUnpackedPlugin(paths, basicPack.NupkgPath);

        var incompatPack = await sdkFixture.PackTestPluginAsync("IncompatibleApiPlugin", "DotRack.TestPlugins.IncompatibleApi.1.0.0.nupkg");
        Assert.True(incompatPack.ExitCode == 0, incompatPack.CombinedOutput);
        InstallUnpackedPlugin(paths, incompatPack.NupkgPath);

        var brokenPack = await sdkFixture.PackTestPluginAsync("BrokenInitPlugin", "DotRack.TestPlugins.BrokenInit.1.0.0.nupkg");
        Assert.True(brokenPack.ExitCode == 0, brokenPack.CombinedOutput);
        InstallUnpackedPlugin(paths, brokenPack.NupkgPath);

        // Also unpack two extra copies of BasicTestPlugin under distinct IDs/commands to test tampering & corrupt manifest
        var tamperedDir = InstallCustomFaultyCopy(paths, basicPack.NupkgPath, "DotRack.TestPlugins.Tampered", "tampered-cmd");
        var depsToTamper = Directory.EnumerateFiles(tamperedDir, "*.deps.json", SearchOption.AllDirectories).First();
        File.AppendAllText(depsToTamper, " ");

        var corruptDir = InstallCustomFaultyCopy(paths, basicPack.NupkgPath, "DotRack.TestPlugins.Corrupt", "corrupt-cmd");
        File.WriteAllText(Path.Combine(corruptDir, PluginManifest.FileName), "{ invalid json");

        // 1. IncompatibleApiPlugin -> degraded (incompatible-api), 0 ALC created, exit 1
        var rtIncompat = new IsolatedPluginRuntime(_registryStore);
        var (incompatCode, incompatOut, incompatErr) = await RunWithRuntimeAsync(paths, rtIncompat, ["incompat"]);
        Assert.Equal(ExitCodes.RuntimeError, incompatCode);
        Assert.Empty(incompatOut);
        Assert.Empty(rtIncompat.LoadedPluginIds);
        Assert.Contains("incompatible-api", incompatErr, StringComparison.OrdinalIgnoreCase);
        AssertDegradedState(paths, "DotRack.TestPlugins.IncompatibleApi", "incompatible-api");

        // 2. BrokenInitPlugin -> Configure() throws -> caught & degraded (activation-failed), exit 1
        var rtBroken = new IsolatedPluginRuntime(_registryStore);
        var (brokenCode, brokenOut, brokenErr) = await RunWithRuntimeAsync(paths, rtBroken, ["broken"]);
        Assert.Equal(ExitCodes.RuntimeError, brokenCode);
        Assert.Empty(brokenOut);
        Assert.Empty(rtBroken.LoadedPluginIds);
        Assert.Contains("Simulated plugin initialization crash", brokenErr, StringComparison.Ordinal);
        Assert.Contains("plugin uninstall DotRack.TestPlugins.BrokenInit", brokenErr, StringComparison.Ordinal);
        AssertDegradedState(paths, "DotRack.TestPlugins.BrokenInit", "activation-failed");

        // 3. Tampered payload -> SHA-256 mismatch -> degraded (integrity-check-failed), 0 ALC created, exit 1
        var rtTampered = new IsolatedPluginRuntime(_registryStore);
        var (tamperedCode, tamperedOut, tamperedErr) = await RunWithRuntimeAsync(paths, rtTampered, ["tampered-cmd"]);
        Assert.Equal(ExitCodes.RuntimeError, tamperedCode);
        Assert.Empty(tamperedOut);
        Assert.Empty(rtTampered.LoadedPluginIds);
        Assert.Contains("integrity-check-failed", tamperedErr, StringComparison.OrdinalIgnoreCase);
        AssertDegradedState(paths, "DotRack.TestPlugins.Tampered", "integrity-check-failed");

        // 4. Corrupt dotrack-plugin.json -> degraded, 0 ALC created, exit 1
        var rtCorrupt = new IsolatedPluginRuntime(_registryStore);
        var (corruptCode, corruptOut, corruptErr) = await RunWithRuntimeAsync(paths, rtCorrupt, ["corrupt-cmd"]);
        Assert.Equal(ExitCodes.RuntimeError, corruptCode);
        Assert.Empty(corruptOut);
        Assert.Empty(rtCorrupt.LoadedPluginIds);
        Assert.Contains("corrupted manifest", corruptErr, StringComparison.OrdinalIgnoreCase);
        AssertDegradedState(paths, "DotRack.TestPlugins.Corrupt", "corrupted manifest");

        // 5. Host built-in commands AND healthy BasicTestPlugin continue working completely unaffected!
        var rtAfterFaults = new IsolatedPluginRuntime(_registryStore);
        var (verCode, _, verErr) = await RunWithRuntimeAsync(paths, rtAfterFaults, ["version"]);
        Assert.Equal(ExitCodes.Success, verCode);
        Assert.Empty(verErr);
        Assert.Empty(rtAfterFaults.LoadedPluginIds);

        var rtHealthy = new IsolatedPluginRuntime(_registryStore);
        var (healthyCode, healthyOut, healthyErr) = await RunWithRuntimeAsync(paths, rtHealthy, ["hello", "-n", "Survivor"]);
        Assert.True(healthyCode == ExitCodes.Success, $"Expected 0, got {healthyCode}. stdout='{healthyOut}', stderr='{healthyErr}'");
        Assert.Empty(healthyErr);
        Assert.Equal($"Hello, Survivor!{Environment.NewLine}", healthyOut);

        // Verify degraded plugins were automatically stripped from command-index.json
        var remainingIndexed = new FileCommandIndexProvider(_registryStore).GetEntries(paths);
        var onlyHealthy = Assert.Single(remainingIndexed);
        Assert.Equal("DotRack.TestPlugins.Basic", onlyHealthy.PluginId);
    }

    private ResolvedHostPaths CreateIsolatedHome(string scenario)
    {
        var root = Path.Combine(_tempHome, scenario);
        Directory.CreateDirectory(root);
        return HostPathsResolver.Resolve(explicitHomeDirectory: root);
    }

    private void InstallUnpackedPlugin(ResolvedHostPaths paths, string nupkgPath)
    {
        using var archive = ZipFile.OpenRead(nupkgPath);
        var manifestEntry = archive.GetEntry(PluginManifest.FileName)
            ?? throw new InvalidOperationException($"Missing {PluginManifest.FileName} in {nupkgPath}");

        PluginManifest manifest;
        using (var reader = new StreamReader(manifestEntry.Open()))
        {
            manifest = PluginManifestSerializer.Deserialize(reader.ReadToEnd());
        }

        var targetDir = PluginDirectoryLayout.GetPluginVersionDirectory(paths, manifest.Id, manifest.Version);
        Directory.CreateDirectory(targetDir);

        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (normalized.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
            {
                var dest = Path.Combine(targetDir, normalized.Replace('/', Path.DirectorySeparatorChar));
                var parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                entry.ExtractToFile(dest, overwrite: true);
            }
        }

        _registryStore.RegisterOrUpdatePlugin(paths, new PluginRegistryEntry
        {
            Id = manifest.Id,
            Version = manifest.Version,
            InstallKind = PluginInstallKind.Installed,
            InstallPath = targetDir,
            Enabled = true,
            Status = PluginStatus.Healthy,
            Commands = [.. manifest.Commands],
        });
    }

    private string InstallCustomFaultyCopy(
        ResolvedHostPaths paths,
        string sourceNupkgPath,
        string fakePluginId,
        string fakeCommandName)
    {
        var targetDir = PluginDirectoryLayout.GetPluginVersionDirectory(paths, fakePluginId, "1.0.0");
        Directory.CreateDirectory(targetDir);

        using var archive = ZipFile.OpenRead(sourceNupkgPath);
        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            if (normalized.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
            {
                var dest = Path.Combine(targetDir, normalized.Replace('/', Path.DirectorySeparatorChar));
                var parent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                entry.ExtractToFile(dest, overwrite: true);
            }
        }

        // Update manifest ID to match fakePluginId while keeping checksum intact
        var manifestPath = Path.Combine(targetDir, PluginManifest.FileName);
        var manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
        manifest.Id = fakePluginId;
        manifest.Commands = [new PluginCommandEntry { Name = fakeCommandName }];
        PluginManifestSerializer.SaveToFile(manifestPath, manifest);

        _registryStore.RegisterOrUpdatePlugin(paths, new PluginRegistryEntry
        {
            Id = fakePluginId,
            Version = manifest.Version,
            InstallKind = PluginInstallKind.Installed,
            InstallPath = targetDir,
            Enabled = true,
            Status = PluginStatus.Healthy,
            Commands = [new PluginCommandEntry { Name = fakeCommandName }],
        });

        return targetDir;
    }

    private void AssertDegradedState(ResolvedHostPaths paths, string pluginId, string expectedReasonFragment)
    {
        var doc = _registryStore.LoadRegistry(paths);
        var entry = doc.Plugins.Single(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(PluginStatus.Degraded, entry.Status);
        Assert.NotNull(entry.DegradedReason);
        Assert.Contains(expectedReasonFragment, entry.DegradedReason, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunWithRuntimeAsync(
        ResolvedHostPaths paths,
        IsolatedPluginRuntime runtime,
        IReadOnlyList<string> args,
        Dictionary<string, string?>? extraEnv = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTRACK_HOME"] = paths.HomeDirectory,
        };

        if (extraEnv is not null)
        {
            foreach (var (k, v) in extraEnv)
            {
                env[k] = v;
            }
        }

        var builder = new DotRackHostBuilder()
            .UseEnvironmentVariables(env)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .AddPluginBootstrapHook(context =>
            {
                var pluginBuilder = new CorePluginBuilder(
                    context.Configuration,
                    context.Services,
                    context.Host,
                    context.Paths,
                    context.Commands);

                var initContext = new PluginInitializationContext(
                    context.Host,
                    context.Paths,
                    context.Configuration,
                    context.Services,
                    new PluginHostOptions { Enabled = true, UseCollectibleLoadContext = true },
                    context.StandardError,
                    context.Stage0.FirstCommandToken,
                    entry => context.Commands.AddPlaceholderCommand(entry.Name, entry.Description, entry.Aliases, entry.PluginId),
                    pluginBuilder: pluginBuilder,
                    removePlaceholderCommand: name => context.Commands.RemovePlaceholderCommand(name),
                    registerDegradedCommand: (entry, diagnostic) =>
                    {
                        context.Commands.AddCommand(entry.Name, cmd =>
                        {
                            cmd.WithAllowUnmatchedTokens()
                                .WithHandler((ctx, _) =>
                                {
                                    ctx.Output.WriteError(diagnostic);
                                    return Task.FromResult(ExitCodes.RuntimeError);
                                });
                            if (entry.Aliases is { Count: > 0 })
                            {
                                cmd.WithAliases([.. entry.Aliases]);
                            }
                        });
                    });

                runtime.Initialize(initContext);
            });

        var code = await builder.RunAsync(args).ConfigureAwait(false);
        return (code, stdout.ToString(), stderr.ToString());
    }
}
