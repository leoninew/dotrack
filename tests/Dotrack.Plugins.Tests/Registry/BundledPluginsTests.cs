using System.IO.Compression;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Core.Configuration;
using Dotrack.Core.Hosting;
using Dotrack.Plugins;
using Dotrack.Plugins.Commands;
using Dotrack.Plugins.Diagnostics;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Loading;
using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Tests.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dotrack.Plugins.Tests.Registry;

public sealed class BundledPluginsTests(SdkLocalFeedFixture sdkFixture)
    : IClassFixture<SdkLocalFeedFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"dotrack-bundled-tests-{Guid.NewGuid():N}");
    private readonly PluginRegistryStore _registryStore = new();
    private readonly HostMetadata _host = new();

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
                // Loaded plugin DLLs on Windows may stay mapped until collectible ALCs are collected or process exits.
            }
        }
    }

    [Fact]
    public async Task FlatDiscovery_ZeroAlcStage1_Stage2Execution_AndNeverWritesPluginsJson()
    {
        var paths = CreateIsolatedPaths("basic-bundled");
        var bundledRoot = Path.Combine(_tempRoot, "bundled-plugins-basic");
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        var bundledDir = ExtractBundledFlat(bundledRoot, "Dotrack.TestPlugins.Basic", basicPack.NupkgPath);

        // Stage 1 on built-in command (`--help`): registers placeholder command, ZERO ALC loaded, NO plugins.json created.
        var rtStage1 = new IsolatedPluginRuntime(_registryStore, bundledPluginsDirectory: bundledRoot);
        var (helpCode, helpOut, helpErr) = await RunWithRuntimeAsync(paths, rtStage1, bundledRoot, ["--help"]);
        Assert.Equal(ExitCodes.Success, helpCode);
        Assert.Empty(helpErr);
        Assert.Empty(rtStage1.LoadedPluginIds);
        Assert.Contains("hello", helpOut, StringComparison.Ordinal);
        Assert.False(File.Exists(PluginDirectoryLayout.GetRegistryFilePath(paths)));

        // Stage 2 on plugin command (`hello`): activates bundled plugin on demand with SHA-256 verification.
        var rtStage2 = new IsolatedPluginRuntime(_registryStore, bundledPluginsDirectory: bundledRoot);
        var (helloCode, helloOut, helloErr) = await RunWithRuntimeAsync(paths, rtStage2, bundledRoot, ["hello", "--name", "Portable"]);
        Assert.Equal(ExitCodes.Success, helloCode);
        Assert.Empty(helloErr);
        Assert.Equal(["Dotrack.TestPlugins.Basic"], rtStage2.LoadedPluginIds);
        Assert.Equal("Hello, Portable!", helloOut.Trim());
        Assert.False(File.Exists(PluginDirectoryLayout.GetRegistryFilePath(paths)));
        Assert.True(Directory.Exists(bundledDir));

        // PluginListCommand text displays `[bundled]` and JSON reports `installKind: "bundled"`.
        var manager = new LocalPluginManager(_registryStore, bundledPluginsDirectory: bundledRoot);
        var (listTextCode, listTextOut, _) = await RunManagerCommandAsync(paths, manager, ["plugin", "list"]);
        Assert.Equal(ExitCodes.Success, listTextCode);
        Assert.Contains("[bundled]", listTextOut, StringComparison.Ordinal);
        Assert.Contains("Dotrack.TestPlugins.Basic 1.0.0 [bundled]", listTextOut, StringComparison.Ordinal);

        var (listJsonCode, listJsonOut, _) = await RunManagerCommandAsync(paths, manager, ["plugin", "list", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, listJsonCode);
        using (var doc = JsonDocument.Parse(listJsonOut))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
            var plugin = doc.RootElement.GetProperty("plugins")[0];
            Assert.Equal("bundled", plugin.GetProperty("installKind").GetString());
        }

        // PluginInfoCommand reports Bundled metadata.
        var (infoCode, infoOut, _) = await RunManagerCommandAsync(paths, manager, ["plugin", "info", "Dotrack.TestPlugins.Basic", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, infoCode);
        using (var doc = JsonDocument.Parse(infoOut))
        {
            Assert.Equal("bundled", doc.RootElement.GetProperty("installKind").GetString());
            Assert.Equal("bundled", doc.RootElement.GetProperty("source").GetString());
        }
    }

    [Fact]
    public async Task DuplicateBundledIds_SelectsHighestSemVer_AndWarnsInStderrAndDoctor()
    {
        var paths = CreateIsolatedPaths("dup-bundled");
        var bundledRoot = Path.Combine(_tempRoot, "bundled-plugins-dup");
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        var dirLow = ExtractBundledFlat(bundledRoot, "basic-a", basicPack.NupkgPath);
        var dirHigh = ExtractBundledFlat(bundledRoot, "basic-b", basicPack.NupkgPath);

        // Bump version in basic-b manifest to 2.0.0 (keeping valid schema structure).
        var highManifestPath = Path.Combine(dirHigh, PluginManifest.FileName);
        var highManifest = PluginManifestSerializer.LoadFromFile(highManifestPath);
        highManifest.Version = "2.0.0";
        PluginManifestSerializer.SaveToFile(highManifestPath, highManifest);

        var discovered = BundledPluginDiscovery.Discover(bundledRoot, HostApiVersion.Current);
        var winner = Assert.Single(discovered.Plugins);
        Assert.Equal("2.0.0", winner.Version);
        Assert.Equal(Path.GetFullPath(dirHigh), winner.InstallPath);
        Assert.Single(discovered.DuplicateWarnings);
        Assert.Contains("2.0.0", discovered.DuplicateWarnings[0], StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(dirLow), discovered.DuplicateWarnings[0], StringComparison.Ordinal);

        // Stage 1 emits duplicate warning to stderr.
        var runtime = new IsolatedPluginRuntime(_registryStore, bundledPluginsDirectory: bundledRoot);
        var (code, _, stderr) = await RunWithRuntimeAsync(paths, runtime, bundledRoot, ["version"]);
        Assert.Equal(ExitCodes.Success, code);
        Assert.Contains("Duplicate bundled plugin id", stderr, StringComparison.Ordinal);

        // Doctor reports duplicate warning check.
        var runner = new DoctorRunner(DoctorRunner.CreateDefaultChecks(
            registryStore: _registryStore,
            bundledPluginsDirectory: bundledRoot));
        var report = await runner.RunAsync(new DoctorContext
        {
            Paths = paths,
            Host = _host,
            Options = new DoctorRunOptions { SkipNetwork = true },
        });
        Assert.Contains(report.Checks, c => c.Name == "plugins.bundled.duplicate" && c.Status == DoctorCheckStatus.Warn);
    }

    [Fact]
    public async Task CorruptAndTamperedBundledPlugins_IsolatedWithoutPersistingToPluginsJson()
    {
        var paths = CreateIsolatedPaths("corrupt-bundled");
        var bundledRoot = Path.Combine(_tempRoot, "bundled-plugins-corrupt");
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        // 1. Corrupt manifest directory
        var corruptDir = Path.Combine(bundledRoot, "Corrupt.Plugin");
        Directory.CreateDirectory(corruptDir);
        await File.WriteAllTextAsync(Path.Combine(corruptDir, PluginManifest.FileName), "{ invalid json ");

        // 2. Healthy bundled plugin with tampered payload byte
        var tamperedDir = ExtractBundledFlat(bundledRoot, "Dotrack.TestPlugins.Basic", basicPack.NupkgPath);
        var dllFile = Directory.EnumerateFiles(tamperedDir, "*.dll", SearchOption.AllDirectories).First();
        await File.WriteAllBytesAsync(dllFile, [0xDE, 0xAD, 0xBE, 0xEF]);

        var discovered = BundledPluginDiscovery.Discover(bundledRoot, HostApiVersion.Current);
        var corruptEntry = discovered.Plugins.Single(p => p.Id == "Corrupt.Plugin");
        Assert.Equal(PluginStatus.Degraded, corruptEntry.Status);
        Assert.False(corruptEntry.Enabled);
        Assert.Equal(PluginInstallKind.Bundled, corruptEntry.InstallKind);

        // Stage 2 fails integrity check on tampered bundled plugin and NEVER writes plugins.json.
        var runtime = new IsolatedPluginRuntime(_registryStore, bundledPluginsDirectory: bundledRoot);
        var (code, _, stderr) = await RunWithRuntimeAsync(paths, runtime, bundledRoot, ["hello"]);
        Assert.Equal(ExitCodes.RuntimeError, code);
        Assert.Contains("integrity-check-failed", stderr, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bundled plugin", stderr, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(PluginDirectoryLayout.GetRegistryFilePath(paths)));

        // Doctor detects both corrupt manifest and tampered payload as Fail.
        var runner = new DoctorRunner(DoctorRunner.CreateDefaultChecks(
            registryStore: _registryStore,
            bundledPluginsDirectory: bundledRoot));
        var report = await runner.RunAsync(new DoctorContext
        {
            Paths = paths,
            Host = _host,
            Options = new DoctorRunOptions { SkipNetwork = true },
        });
        Assert.True(report.HasFailures);
        Assert.Contains(report.Checks, c => c.Name == "plugin.Corrupt.Plugin" && c.Status == DoctorCheckStatus.Fail);
        Assert.Contains(report.Checks, c => c.Name == "plugin.Dotrack.TestPlugins.Basic" && c.Status == DoctorCheckStatus.Fail);
    }

    [Fact]
    public async Task UserOverride_TakesPrecedence_BlocksOtherIdConflict_FallsBackOnUninstall_AndProtectsReadOnlyBundled()
    {
        var paths = CreateIsolatedPaths("override-bundled");
        var bundledRoot = Path.Combine(_tempRoot, "bundled-plugins-override");
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        var bundledDir = ExtractBundledFlat(bundledRoot, "Dotrack.TestPlugins.Basic", basicPack.NupkgPath);
        var manager = new LocalPluginManager(_registryStore, bundledPluginsDirectory: bundledRoot);

        // 1. Mutating operations on bundled-only plugin throw PluginRegistryException and never delete read-only files.
        Assert.Throws<PluginRegistryException>(() => manager.Uninstall(paths, "Dotrack.TestPlugins.Basic"));
        Assert.Throws<PluginRegistryException>(() => manager.Disable(paths, "Dotrack.TestPlugins.Basic"));
        Assert.Throws<PluginRegistryException>(() => manager.Enable(paths, "Dotrack.TestPlugins.Basic"));
        Assert.Throws<PluginRegistryException>(() => manager.Unlink(paths, "Dotrack.TestPlugins.Basic"));
        Assert.True(Directory.Exists(bundledDir));
        Assert.False(File.Exists(PluginDirectoryLayout.GetRegistryFilePath(paths)));

        // CLI uninstall returns RuntimeError with clean stderr message.
        var (cliUninstallCode, _, cliUninstallErr) = await RunManagerCommandAsync(paths, manager, ["plugin", "uninstall", "Dotrack.TestPlugins.Basic"]);
        Assert.Equal(ExitCodes.RuntimeError, cliUninstallCode);
        Assert.Contains("read-only bundled", cliUninstallErr, StringComparison.OrdinalIgnoreCase);

        // 2. Installing a DIFFERENT plugin with colliding top-level command ('hello') is rejected.
        var conflictPack = await sdkFixture.PackTestPluginAsync("RefitAndConflictPlugin", "Dotrack.TestPlugins.RefitAndConflict.1.2.0-beta.1.nupkg");
        Assert.True(conflictPack.ExitCode == 0, conflictPack.CombinedOutput);
        var conflictNupkg = Path.Combine(_tempRoot, "conflict-hello.nupkg");
        File.Copy(conflictPack.NupkgPath, conflictNupkg, overwrite: true);
        InjectTopLevelCommandIntoNupkg(conflictNupkg, "hello");
        var conflictEx = Assert.Throws<PluginOperationException>(() =>
            manager.InstallFromPackage(paths, _host, conflictNupkg));
        Assert.Contains("conflicts with enabled plugin", conflictEx.Message, StringComparison.OrdinalIgnoreCase);

        // 3. Installing the SAME plugin id smoothly overrides the bundled copy.
        var overrideResult = manager.InstallFromPackage(paths, _host, basicPack.NupkgPath);
        Assert.Equal(PluginInstallKind.Installed, overrideResult.Entry.InstallKind);
        var listedWhileOverridden = Assert.Single(manager.List(paths));
        Assert.Equal(PluginInstallKind.Installed, listedWhileOverridden.InstallKind);

        // Disabling the user override keeps the bundled copy shadowed in Stage 1.
        manager.Disable(paths, "Dotrack.TestPlugins.Basic");
        var indexProvider = new FileCommandIndexProvider(_registryStore, bundledRoot);
        Assert.Empty(indexProvider.GetEntries(paths));

        // 4. Uninstalling the user override automatically falls back to the bundled copy without touching bundledDir.
        manager.Uninstall(paths, "Dotrack.TestPlugins.Basic");
        var listedAfterUninstall = Assert.Single(manager.List(paths));
        Assert.Equal(PluginInstallKind.Bundled, listedAfterUninstall.InstallKind);
        Assert.True(Directory.Exists(bundledDir));
        Assert.Contains(indexProvider.GetEntries(paths), e => e.Name == "hello");
    }

    [Fact]
    public async Task HigherVersionBundled_SupersedesOlderInstalled_WhileRespectingDisabledAndLinkedAndShowingShadowNotice()
    {
        var paths = CreateIsolatedPaths("semver-precedence");
        var bundledRoot = Path.Combine(_tempRoot, "bundled-plugins-semver");
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        var bundledDir = ExtractBundledFlat(bundledRoot, "Dotrack.TestPlugins.Basic", basicPack.NupkgPath);
        var manager = new LocalPluginManager(_registryStore, bundledPluginsDirectory: bundledRoot);

        // 1. Same version Installed (1.0.0) shadows Bundled (1.0.0) and shows explicit shadow notice in `plugin list`.
        manager.InstallFromPackage(paths, _host, basicPack.NupkgPath);
        var (sameCode, sameOut, _) = await RunManagerCommandAsync(paths, manager, ["plugin", "list"]);
        Assert.Equal(ExitCodes.Success, sameCode);
        Assert.Contains("[enabled]", sameOut, StringComparison.Ordinal);
        Assert.Contains("overrides bundled 1.0.0", sameOut, StringComparison.Ordinal);

        // 2. Bump bundled manifest to 2.0.0 -> strictly higher Bundled (2.0.0) supersedes older Installed (1.0.0).
        var manifestPath = Path.Combine(bundledDir, PluginManifest.FileName);
        var manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
        manifest.Version = "2.0.0";
        PluginManifestSerializer.SaveToFile(manifestPath, manifest);

        var effectiveDoc = _registryStore.LoadEffectiveRegistry(paths, bundledRoot, HostApiVersion.Current);
        var effectivePlugin = Assert.Single(effectiveDoc.Plugins);
        Assert.Equal(PluginInstallKind.Bundled, effectivePlugin.InstallKind);
        Assert.Equal("2.0.0", effectivePlugin.Version);
        Assert.Equal("newer than installed 1.0.0", effectivePlugin.ShadowNotice);

        // Stage 1 command index resolves the newer bundled plugin too.
        var indexProvider = new FileCommandIndexProvider(_registryStore, bundledRoot);
        var stage1Entry = Assert.Single(indexProvider.GetEntries(paths, bundledRoot, HostApiVersion.Current, out _));
        Assert.Equal("Dotrack.TestPlugins.Basic", stage1Entry.PluginId);
        Assert.Equal("hello", stage1Entry.Name);

        var (newerCode, newerOut, _) = await RunManagerCommandAsync(paths, manager, ["plugin", "list"]);
        Assert.Equal(ExitCodes.Success, newerCode);
        Assert.Contains("2.0.0 [bundled]", newerOut, StringComparison.Ordinal);
        Assert.Contains("newer than installed 1.0.0", newerOut, StringComparison.Ordinal);

        // 3. Explicit `plugin disable` on the user entry is respected even when bundled is newer.
        manager.Disable(paths, "Dotrack.TestPlugins.Basic");
        var disabledEffective = Assert.Single(_registryStore.LoadEffectiveRegistry(paths, bundledRoot, HostApiVersion.Current).Plugins);
        Assert.Equal(PluginInstallKind.Installed, disabledEffective.InstallKind);
        Assert.False(disabledEffective.Enabled);
        Assert.Empty(indexProvider.GetEntries(paths, bundledRoot, HostApiVersion.Current, out _));

        // 4. Uninstalling the stale user override cleans plugins.json and exposes clean Bundled 2.0.0 with no shadow notice.
        manager.Uninstall(paths, "Dotrack.TestPlugins.Basic");
        var cleanEffective = Assert.Single(_registryStore.LoadEffectiveRegistry(paths, bundledRoot, HostApiVersion.Current).Plugins);
        Assert.Equal(PluginInstallKind.Bundled, cleanEffective.InstallKind);
        Assert.Equal("2.0.0", cleanEffective.Version);
        Assert.Null(cleanEffective.ShadowNotice);

        // 5. Linked developer plugin always wins over higher-version bundled plugin.
        var linkedEntry = new PluginRegistryEntry
        {
            Id = "Dotrack.TestPlugins.Basic",
            Version = "1.0.0",
            InstallKind = PluginInstallKind.Linked,
            Enabled = true,
            Status = PluginStatus.Healthy,
        };
        Assert.False(PluginRegistryStore.ShouldBundledPrecedeUser(linkedEntry, cleanEffective));
    }

    private ResolvedHostPaths CreateIsolatedPaths(string name)
    {
        var home = Path.Combine(_tempRoot, name);
        Directory.CreateDirectory(home);
        return HostPathsResolver.Resolve(explicitHomeDirectory: home);
    }

    private static string ExtractBundledFlat(string bundledRoot, string folderName, string nupkgPath)
    {
        var targetDir = Path.Combine(bundledRoot, folderName);
        Directory.CreateDirectory(targetDir);
        using var zip = ZipFile.OpenRead(nupkgPath);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (!normalized.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase) &&
                !normalized.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var destPath = Path.Combine(targetDir, normalized.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, overwrite: true);
        }

        return targetDir;
    }

    private static void InjectTopLevelCommandIntoNupkg(string nupkgPath, string commandName)
    {
        using var zip = ZipFile.Open(nupkgPath, ZipArchiveMode.Update);
        var entry = zip.GetEntry(PluginManifest.FileName)!;
        PluginManifest manifest;
        using (var reader = new StreamReader(entry.Open()))
        {
            manifest = PluginManifestSerializer.Deserialize(reader.ReadToEnd());
        }

        manifest.Commands = [.. manifest.Commands, new PluginCommandEntry { Name = commandName, Description = "Conflicting command" }];
        entry.Delete();
        var updated = zip.CreateEntry(PluginManifest.FileName);
        using var writer = new StreamWriter(updated.Open());
        writer.Write(PluginManifestSerializer.Serialize(manifest));
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunWithRuntimeAsync(
        ResolvedHostPaths paths,
        IsolatedPluginRuntime runtime,
        string bundledRoot,
        string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = new PluginHostOptions
        {
            Enabled = true,
            UseCollectibleLoadContext = true,
            BundledPluginsDirectory = bundledRoot,
        };

        var code = await new DotrackHostBuilder()
            .UseHomeDirectory(paths.HomeDirectory)
            .UseBundledDefaultsDirectory(null)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .AddPluginBootstrapHook(ctx =>
            {
                var pluginBuilder = new CorePluginBuilder(
                    ctx.Configuration,
                    ctx.Services,
                    ctx.Host,
                    ctx.Paths,
                    ctx.Commands,
                    deferCommit: true);

                runtime.Initialize(new PluginInitializationContext(
                    ctx.Host,
                    ctx.Paths,
                    ctx.Configuration,
                    ctx.Services,
                    options,
                    ctx.StandardError,
                    ctx.Stage0.FirstCommandToken,
                    registerPlaceholderCommand: entry => ctx.Commands.AddPlaceholderCommand(
                        entry.Name,
                        entry.Description,
                        entry.Aliases,
                        entry.PluginId),
                    pluginBuilder: pluginBuilder,
                    removePlaceholderCommand: name => ctx.Commands.RemovePlaceholderCommand(name),
                    registerDegradedCommand: (entry, diagnostic) => ctx.Commands.AddCommand(entry.Name, cmd =>
                    {
                        cmd.WithAllowUnmatchedTokens()
                            .WithHandler((cmdCtx, _) =>
                            {
                                cmdCtx.Output.WriteError(diagnostic);
                                return Task.FromResult(ExitCodes.RuntimeError);
                            });
                    }),
                    commitPluginRegistration: pluginBuilder.Commit));
            })
            .RunAsync(args);

        return (code, stdout.ToString(), stderr.ToString());
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunManagerCommandAsync(
        ResolvedHostPaths paths,
        LocalPluginManager manager,
        string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var code = await new DotrackHostBuilder()
            .UseHomeDirectory(paths.HomeDirectory)
            .UseBundledDefaultsDirectory(null)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .ConfigureServices((services, _) => services.AddSingleton(manager))
            .ConfigureCommands(commands =>
            {
                commands
                    .AddCommand<PluginCommand>()
                    .AddCommand<PluginListCommand>()
                    .AddCommand<PluginInfoCommand>()
                    .AddCommand<PluginUninstallCommand>()
                    .AddCommand<PluginEnableCommand>()
                    .AddCommand<PluginDisableCommand>()
                    .AddCommand<PluginUnlinkCommand>();
            })
            .RunAsync(args);

        return (code, stdout.ToString(), stderr.ToString());
    }
}
