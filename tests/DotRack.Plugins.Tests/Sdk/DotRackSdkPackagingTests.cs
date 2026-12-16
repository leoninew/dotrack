using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using DotRack.Abstractions.Host;
using DotRack.Plugins.Manifest;
using Xunit;

namespace DotRack.Plugins.Tests.Sdk;

public sealed class DotRackSdkPackagingTests(SdkLocalFeedFixture fixture) : IClassFixture<SdkLocalFeedFixture>
{
    [Fact]
    public async Task BasicTestPlugin_PacksCleanlyWithDualTargetsZeroWarningsAndValidChecksum()
    {
        var result = await fixture.PackTestPluginAsync("BasicTestPlugin", "DotRack.TestPlugins.Basic.1.0.0.nupkg");

        Assert.True(result.ExitCode == 0, $"dotnet pack failed:\n{result.CombinedOutput}");
        Assert.DoesNotContain("NU5100", result.CombinedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NU5128", result.CombinedOutput, StringComparison.OrdinalIgnoreCase);

        // Verify local plugin-link manifests were generated in per-TFM build outputs
        var net8LocalManifest = Path.Combine(result.ProjectDirectory, "bin", "Release", "net8.0", PluginManifest.FileName);
        var net10LocalManifest = Path.Combine(result.ProjectDirectory, "bin", "Release", "net10.0", PluginManifest.FileName);
        Assert.True(File.Exists(net8LocalManifest), "Expected local net8.0 dotrack-plugin.json.");
        Assert.True(File.Exists(net10LocalManifest), "Expected local net10.0 dotrack-plugin.json.");

        var localParsed = PluginManifestSerializer.LoadFromFile(net8LocalManifest);
        Assert.Equal("BasicTestPlugin.dll", localParsed.Targets["net8.0"].Assembly);
        Assert.Equal("BasicTestPlugin.deps.json", localParsed.Targets["net8.0"].DepsFile);

        // Inspect packed .nupkg structure, nuspec, manifest, whitelist stripping, and SHA-256 integrity
        var inspection = InspectAndVerifyPackage(result.NupkgPath, "DotRack.TestPlugins.Basic", "1.0.0", HostApiVersion.Current);

        Assert.Contains("DotRackPlugin", inspection.PackageTypes);
        Assert.Empty(inspection.NuspecDependencies);
        Assert.True(inspection.Manifest.Targets.ContainsKey("net8.0"));
        Assert.True(inspection.Manifest.Targets.ContainsKey("net10.0"));
        Assert.Equal("DotRack.TestPlugins.Basic.BasicPluginEntry", inspection.Manifest.Targets["net8.0"].EntryType);
        Assert.Equal("dotrack/net8.0/BasicTestPlugin.dll", inspection.Manifest.Targets["net8.0"].Assembly);
        Assert.Equal("dotrack/net10.0/BasicTestPlugin.deps.json", inspection.Manifest.Targets["net10.0"].DepsFile);

        // Only top-level [Command] ("hello") should appear in manifest, NOT subcommand ("sub")
        var cmd = Assert.Single(inspection.Manifest.Commands);
        Assert.Equal("hello", cmd.Name);
        Assert.Equal(["hi"], cmd.Aliases);

        // Confirm none of the 5 shared whitelist DLLs were packed under dotrack/
        AssertNoSharedWhitelistDlls(inspection.EntryPaths);
    }

    [Fact]
    public async Task RefitAndConflictPlugin_PacksRefitNewtonsoftAndDepsJsonWithoutSharedWhitelistDlls()
    {
        var result = await fixture.PackTestPluginAsync(
            "RefitAndConflictPlugin",
            "DotRack.TestPlugins.RefitAndConflict.1.2.0-beta.1.nupkg");

        Assert.True(result.ExitCode == 0, $"dotnet pack failed:\n{result.CombinedOutput}");
        Assert.DoesNotContain("NU5100", result.CombinedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NU5128", result.CombinedOutput, StringComparison.OrdinalIgnoreCase);

        var inspection = InspectAndVerifyPackage(
            result.NupkgPath,
            "DotRack.TestPlugins.RefitAndConflict",
            "1.2.0-beta.1",
            HostApiVersion.Current);

        Assert.Contains("DotRackPlugin", inspection.PackageTypes);
        Assert.Contains("dotrack/net8.0/Refit.dll", inspection.EntryPaths);
        Assert.Contains("dotrack/net8.0/Newtonsoft.Json.dll", inspection.EntryPaths);
        Assert.Contains("dotrack/net8.0/RefitAndConflictPlugin.deps.json", inspection.EntryPaths);
        Assert.Contains("dotrack/net10.0/Refit.dll", inspection.EntryPaths);
        Assert.Contains("dotrack/net10.0/Newtonsoft.Json.dll", inspection.EntryPaths);
        Assert.Contains("dotrack/net10.0/RefitAndConflictPlugin.deps.json", inspection.EntryPaths);

        var cmd = Assert.Single(inspection.Manifest.Commands);
        Assert.Equal("refit-echo", cmd.Name);
        Assert.Equal(["recho"], cmd.Aliases);

        AssertNoSharedWhitelistDlls(inspection.EntryPaths);
    }

    [Fact]
    public async Task SingleTargetAndIncompatiblePlugins_EmitAccurateTargetMapsAndApiMetadata()
    {
        var net8Pack = await fixture.PackTestPluginAsync("Net8OnlyTestPlugin", "DotRack.TestPlugins.Net8Only.1.0.0.nupkg");
        Assert.True(net8Pack.ExitCode == 0, net8Pack.CombinedOutput);
        var net8Info = InspectAndVerifyPackage(net8Pack.NupkgPath, "DotRack.TestPlugins.Net8Only", "1.0.0", HostApiVersion.Current);
        Assert.Single(net8Info.Manifest.Targets);
        Assert.True(net8Info.Manifest.Targets.ContainsKey("net8.0"));
        Assert.Equal("net8.0", TargetFrameworkSelector.Select(net8Info.Manifest, "net10.0").SelectedTargetFramework);

        var net10Pack = await fixture.PackTestPluginAsync("Net10OnlyTestPlugin", "DotRack.TestPlugins.Net10Only.1.0.0.nupkg");
        Assert.True(net10Pack.ExitCode == 0, net10Pack.CombinedOutput);
        var net10Info = InspectAndVerifyPackage(net10Pack.NupkgPath, "DotRack.TestPlugins.Net10Only", "1.0.0", HostApiVersion.Current);
        Assert.Single(net10Info.Manifest.Targets);
        Assert.True(net10Info.Manifest.Targets.ContainsKey("net10.0"));
        var rejectedOnNet8 = TargetFrameworkSelector.Select(net10Info.Manifest, "net8.0");
        Assert.False(rejectedOnNet8.IsSuccess);
        Assert.Contains(".NET 10", rejectedOnNet8.ErrorMessage, StringComparison.Ordinal);

        var incompatPack = await fixture.PackTestPluginAsync(
            "IncompatibleApiPlugin",
            "DotRack.TestPlugins.IncompatibleApi.1.0.0.nupkg");
        Assert.True(incompatPack.ExitCode == 0, incompatPack.CombinedOutput);
        var incompatInfo = InspectAndVerifyPackage(
            incompatPack.NupkgPath,
            "DotRack.TestPlugins.IncompatibleApi",
            "1.0.0",
            hostApiVersion: null);
        Assert.Equal("9.9", incompatInfo.Manifest.HostApiVersion);
        var compatCheck = ManifestValidator.Validate(incompatInfo.Manifest, HostApiVersion.Current);
        Assert.False(compatCheck.IsValid);
        Assert.True(compatCheck.IsIncompatibleApi);
    }

    [Fact]
    public async Task StaticScanner_BlocksMissingEntryMultipleEntriesDuplicateCommandsAndForbiddenHostRefs()
    {
        // 1. Missing IDotRackPlugin -> DOTRACK002
        var missingRes = await fixture.BuildInlinePluginAsync(
            "MissingEntryPlugin",
            """
            using DotRack.Abstractions.Commands;
            namespace InvalidPlugins;
            [Command("orphan")]
            public sealed class OrphanCommand : CommandBase;
            """);
        Assert.NotEqual(0, missingRes.ExitCode);
        Assert.Contains("DOTRACK002", missingRes.CombinedOutput, StringComparison.Ordinal);

        // 2. Multiple IDotRackPlugin implementations -> DOTRACK003
        var multipleRes = await fixture.BuildInlinePluginAsync(
            "MultipleEntriesPlugin",
            """
            using DotRack.Abstractions.Plugins;
            namespace InvalidPlugins;
            public sealed class EntryA : IDotRackPlugin { public void Configure(IPluginBuilder builder) { } }
            public sealed class EntryB : IDotRackPlugin { public void Configure(IPluginBuilder builder) { } }
            """);
        Assert.NotEqual(0, multipleRes.ExitCode);
        Assert.Contains("DOTRACK003", multipleRes.CombinedOutput, StringComparison.Ordinal);

        // 3. Duplicate top-level command name/alias -> DOTRACK004
        var dupCmdRes = await fixture.BuildInlinePluginAsync(
            "DuplicateCommandsPlugin",
            """
            using DotRack.Abstractions.Commands;
            using DotRack.Abstractions.Plugins;
            namespace InvalidPlugins;
            public sealed class ValidEntry : IDotRackPlugin { public void Configure(IPluginBuilder builder) { } }
            [Command("dup", Aliases = ["d"])]
            public sealed class CmdA : CommandBase;
            [Command("d")]
            public sealed class CmdB : CommandBase;
            """);
        Assert.NotEqual(0, dupCmdRes.ExitCode);
        Assert.Contains("DOTRACK004", dupCmdRes.CombinedOutput, StringComparison.Ordinal);

        // 4. Forbidden reference to DotRack.Core -> DOTRACK001
        // Reference the already-built net8.0 DotRack.Core.dll via HintPath (matching BuildInlinePluginAsync's net8.0 TFM)
        // so the inline test build never mutates src/DotRack.Core/obj or src/DotRack.Abstractions/obj while other tests run in parallel.
        var buildConfig =
#if DEBUG
            "Debug";
#else
            "Release";
#endif
        var coreAssemblyPath = Path.Combine(fixture.RepoRoot, "src", "DotRack.Core", "bin", buildConfig, "net8.0", "DotRack.Core.dll");
        Assert.True(File.Exists(coreAssemblyPath), $"Expected '{coreAssemblyPath}' to exist.");
        var forbiddenRefRes = await fixture.BuildInlinePluginAsync(
            "ForbiddenRefPlugin",
            """
            using DotRack.Abstractions.Plugins;
            using DotRack.Core.Commands;
            namespace InvalidPlugins;
            public sealed class BadRefEntry : IDotRackPlugin
            {
                public void Configure(IPluginBuilder builder)
                {
                    _ = new CommandRegistry();
                }
            }
            """,
            extraAssemblyReference: coreAssemblyPath);
        Assert.NotEqual(0, forbiddenRefRes.ExitCode);
        Assert.Contains("DOTRACK001", forbiddenRefRes.CombinedOutput, StringComparison.Ordinal);
    }

    private static PackageInspection InspectAndVerifyPackage(
        string nupkgPath,
        string expectedId,
        string expectedVersion,
        HostApiVersion? hostApiVersion)
    {
        Assert.True(File.Exists(nupkgPath), $"Expected package '{nupkgPath}' to exist.");

        var unpackDir = Path.Combine(Path.GetTempPath(), $"dotrack-unpack-{Guid.NewGuid():N}");
        Directory.CreateDirectory(unpackDir);

        try
        {
            using var archive = ZipFile.OpenRead(nupkgPath);
            var entryPaths = archive.Entries
                .Select(static e => e.FullName.Replace('\\', '/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Inspect .nuspec
            var nuspecEntry = archive.Entries.Single(static e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
            XDocument nuspecDoc;
            using (var stream = nuspecEntry.Open())
            {
                nuspecDoc = XDocument.Load(stream);
            }

            var packageTypes = nuspecDoc
                .Descendants()
                .Where(static el => el.Name.LocalName == "packageType")
                .Select(static el => el.Attribute("name")?.Value ?? string.Empty)
                .ToArray();

            var dependencies = nuspecDoc
                .Descendants()
                .Where(static el => el.Name.LocalName == "dependency")
                .Select(static el => el.Attribute("id")?.Value ?? string.Empty)
                .ToArray();

            // Extract root dotrack-plugin.json and all dotrack/** payload entries to verify checksums
            foreach (var entry in archive.Entries)
            {
                var normalized = entry.FullName.Replace('\\', '/');
                if (normalized.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
                    normalized.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
                {
                    var destination = Path.Combine(unpackDir, normalized.Replace('/', Path.DirectorySeparatorChar));
                    var parent = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    entry.ExtractToFile(destination, overwrite: true);
                }
            }

            var manifestPath = Path.Combine(unpackDir, PluginManifest.FileName);
            Assert.True(File.Exists(manifestPath), "Packed .nupkg is missing root dotrack-plugin.json.");

            var manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
            var validation = ManifestValidator.Validate(
                manifest,
                hostApiVersion: hostApiVersion,
                expectedPackageId: expectedId,
                expectedPackageVersion: expectedVersion);

            Assert.True(validation.IsValid, $"Manifest validation failed: {string.Join("; ", validation.Errors)}");
            Assert.True(
                PayloadChecksumCalculator.VerifyDirectoryIntegrity(unpackDir, manifest, out var integrityError),
                $"Integrity check failed: {integrityError}");

            return new PackageInspection(manifest, entryPaths, packageTypes, dependencies);
        }
        finally
        {
            if (Directory.Exists(unpackDir))
            {
                Directory.Delete(unpackDir, recursive: true);
            }
        }
    }

    private static void AssertNoSharedWhitelistDlls(HashSet<string> entryPaths)
    {
        foreach (var entryPath in entryPaths)
        {
            if (!entryPath.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = Path.GetFileName(entryPath);
            Assert.False(
                SharedContractWhitelist.IsShared(fileName),
                $"Shared host contract DLL '{fileName}' must not be packed inside plugin payload ('{entryPath}').");
        }
    }

    private sealed record PackageInspection(
        PluginManifest Manifest,
        HashSet<string> EntryPaths,
        string[] PackageTypes,
        string[] NuspecDependencies);
}

public sealed class SdkLocalFeedFixture : IAsyncLifetime
{
    private readonly string _workspaceRoot;
    private static readonly SemaphoreSlim SharedFeedGate = new(1, 1);
    private static readonly SemaphoreSlim SubprocessGate = new(2, 2);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> PluginPackLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, PackPluginResult> PackedPluginCache = new(StringComparer.OrdinalIgnoreCase);
    private static string? s_sharedWorkspaceRoot;
    private static string? s_sharedFeedDir;
    private static string? s_sharedNuGetConfigPath;
    private static string? s_sharedSdkVersion;
    private static int s_processExitRegistered;

    private readonly string _feedDir;
    private readonly string _globalPackagesDir;
    private readonly string _nugetConfigPath;
    private readonly ConcurrentDictionary<string, PackPluginResult> _materializedInWorkspace = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _workspaceMaterializeLocks = new(StringComparer.OrdinalIgnoreCase);
    private string _sdkTestVersion;

    public SdkLocalFeedFixture()
    {
        RepoRoot = FindRepoRoot();
        var baseVersion = new DotRack.Core.Hosting.HostMetadata().Version.Split('-', '+')[0];
        _sdkTestVersion = $"{baseVersion}-sdktest.{Guid.NewGuid():N}"[..24];
        _workspaceRoot = Path.Combine(Path.GetTempPath(), $"dotrack-sdk-fixture-{Guid.NewGuid():N}");
        _feedDir = Path.Combine(_workspaceRoot, "feed");
        _globalPackagesDir = Path.Combine(_workspaceRoot, "nuget-cache");
        _nugetConfigPath = Path.Combine(_workspaceRoot, "NuGet.config");
    }

    public string RepoRoot { get; }

    public string NuGetConfigPath => _nugetConfigPath;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_feedDir);
        Directory.CreateDirectory(_globalPackagesDir);

        // Configure isolated globalPackagesFolder + fallback to existing local NuGet global packages folder so tests stay fast and never pollute user cache.
        var ambientNugetCache = global::NuGet.Configuration.SettingsUtility.GetGlobalPackagesFolder(
            global::NuGet.Configuration.Settings.LoadDefaultSettings(RepoRoot));

        var fallbackSection = Directory.Exists(ambientNugetCache)
            ? $"  <fallbackPackageFolders>\n    <add key=\"AmbientCache\" value=\"{System.Security.SecurityElement.Escape(ambientNugetCache)}\" />\n  </fallbackPackageFolders>"
            : string.Empty;

        await WriteNuGetConfigAsync(_nugetConfigPath, _globalPackagesDir, _feedDir, fallbackSection).ConfigureAwait(false);

        // Pack DotRack.Abstractions and DotRack.Sdk ONCE per test process and reuse across all fixtures in this process.
        await SharedFeedGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (s_sharedFeedDir is not null && s_sharedSdkVersion is not null && Directory.Exists(s_sharedFeedDir))
            {
                _sdkTestVersion = s_sharedSdkVersion;
                foreach (var nupkg in Directory.EnumerateFiles(s_sharedFeedDir, "*.nupkg"))
                {
                    File.Copy(nupkg, Path.Combine(_feedDir, Path.GetFileName(nupkg)), overwrite: true);
                }
            }
            else
            {
                var abstractionsProj = Path.Combine(RepoRoot, "src", "DotRack.Abstractions", "DotRack.Abstractions.csproj");
                var sdkProj = Path.Combine(RepoRoot, "src", "DotRack.Sdk", "DotRack.Sdk.csproj");
                var configuration =
#if DEBUG
                    "Debug";
#else
                    "Release";
#endif
                var sharedWorkspace = Path.Combine(Path.GetTempPath(), $"dotrack-shared-sdk-ws-{Environment.ProcessId}-{Guid.NewGuid():N}");
                var sharedFeed = Path.Combine(sharedWorkspace, "feed");
                var sharedGlobalPackages = Path.Combine(sharedWorkspace, "nuget-cache");
                var sharedNuGetConfig = Path.Combine(sharedWorkspace, "NuGet.config");
                Directory.CreateDirectory(sharedFeed);
                Directory.CreateDirectory(sharedGlobalPackages);

                await WriteNuGetConfigAsync(sharedNuGetConfig, sharedGlobalPackages, sharedFeed, fallbackSection).ConfigureAwait(false);
                await WriteTestPluginPropsAsync(sharedWorkspace, _sdkTestVersion).ConfigureAwait(false);

                await using (await AcquirePackLockAsync().ConfigureAwait(false))
                {
                    var packAbs = await RunDotnetAsync(
                        [
                            "pack",
                            abstractionsProj,
                            "-c", configuration,
                            "--no-restore",
                            "-o", sharedFeed,
                            $"-p:PackageVersion={_sdkTestVersion}",
                            $"-p:Version={_sdkTestVersion}",
                            "-m:1",
                            "-nr:false",
                        ],
                        RepoRoot).ConfigureAwait(false);

                    if (packAbs.ExitCode != 0)
                    {
                        throw new InvalidOperationException($"Failed to pack DotRack.Abstractions:\n{packAbs.CombinedOutput}");
                    }

                    var packSdk = await RunDotnetAsync(
                        [
                            "pack",
                            sdkProj,
                            "-c", configuration,
                            "--no-restore",
                            "-o", sharedFeed,
                            $"-p:PackageVersion={_sdkTestVersion}",
                            $"-p:Version={_sdkTestVersion}",
                            "-m:1",
                            "-nr:false",
                        ],
                        RepoRoot).ConfigureAwait(false);

                    if (packSdk.ExitCode != 0)
                    {
                        throw new InvalidOperationException($"Failed to pack DotRack.Sdk:\n{packSdk.CombinedOutput}");
                    }
                }

                s_sharedWorkspaceRoot = sharedWorkspace;
                s_sharedFeedDir = sharedFeed;
                s_sharedNuGetConfigPath = sharedNuGetConfig;
                s_sharedSdkVersion = _sdkTestVersion;
                RegisterProcessExitCleanup();

                foreach (var nupkg in Directory.EnumerateFiles(sharedFeed, "*.nupkg"))
                {
                    File.Copy(nupkg, Path.Combine(_feedDir, Path.GetFileName(nupkg)), overwrite: true);
                }
            }
        }
        finally
        {
            SharedFeedGate.Release();
        }

        // Write isolated Directory.Build.props & Directory.Packages.props inside workspace for test plugins
        await WriteTestPluginPropsAsync(_workspaceRoot, _sdkTestVersion).ConfigureAwait(false);
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_workspaceRoot))
        {
            try
            {
                Directory.Delete(_workspaceRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup if loaded plugin DLLs or MSBuild nodes hold transient handles on Windows.
            }
        }

        return Task.CompletedTask;
    }

    public async Task<PackPluginResult> PackTestPluginAsync(
        string pluginFolderName,
        string expectedNupkgFileName,
        string? versionOverride = null)
    {
        var cacheKey = $"{pluginFolderName}@{versionOverride ?? "default"}";
        if (_materializedInWorkspace.TryGetValue(cacheKey, out var alreadyMaterialized))
        {
            return alreadyMaterialized;
        }

        var keyLock = PluginPackLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));

        PackPluginResult cached;
        await keyLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!PackedPluginCache.TryGetValue(cacheKey, out cached!))
            {
                var sharedWorkspace = s_sharedWorkspaceRoot
                    ?? throw new InvalidOperationException("SdkLocalFeedFixture has not been initialized.");
                var sharedNuGetConfig = s_sharedNuGetConfigPath
                    ?? throw new InvalidOperationException("SdkLocalFeedFixture has not been initialized.");

                var safeFolder = string.IsNullOrWhiteSpace(versionOverride)
                    ? pluginFolderName
                    : $"{pluginFolderName}-{versionOverride}";
                var sourceDir = Path.Combine(RepoRoot, "tests", "TestPlugins", pluginFolderName);
                var sharedCopyDir = Path.Combine(sharedWorkspace, "plugins", safeFolder);
                var sharedPackOutDir = Path.Combine(sharedWorkspace, "packed", safeFolder);
                Directory.CreateDirectory(sharedCopyDir);
                Directory.CreateDirectory(sharedPackOutDir);

                foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
                {
                    File.Copy(file, Path.Combine(sharedCopyDir, Path.GetFileName(file)), overwrite: true);
                }

                var csprojPath = Path.Combine(sharedCopyDir, $"{pluginFolderName}.csproj");
                var packArgs = new List<string>
                {
                    "pack",
                    csprojPath,
                    "-c", "Release",
                    "-o", sharedPackOutDir,
                    "--configfile", sharedNuGetConfig,
                    "-m:1",
                    "-nr:false",
                };
                if (!string.IsNullOrWhiteSpace(versionOverride))
                {
                    packArgs.Add($"-p:Version={versionOverride}");
                }

                var res = await RunDotnetThrottledAsync(packArgs, sharedCopyDir).ConfigureAwait(false);

                cached = new PackPluginResult(
                    res.ExitCode,
                    res.CombinedOutput,
                    sharedCopyDir,
                    Path.Combine(sharedPackOutDir, expectedNupkgFileName));

                if (res.ExitCode == 0)
                {
                    PackedPluginCache[cacheKey] = cached;
                }
            }
        }
        finally
        {
            keyLock.Release();
        }

        // Materialize an isolated per-fixture copy ONCE (excluding obj/) so tests never share mutable project directories
        // and repeated calls within the same fixture never overwrite DLLs already memory-mapped by a PluginLoadContext on Windows.
        var materializeLock = _workspaceMaterializeLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await materializeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_materializedInWorkspace.TryGetValue(cacheKey, out var existing))
            {
                return existing;
            }

            var destSubDir = string.IsNullOrWhiteSpace(versionOverride)
                ? pluginFolderName
                : $"{pluginFolderName}-{versionOverride}";
            var copyDir = Path.Combine(_workspaceRoot, "plugins", destSubDir);
            var packOutDir = Path.Combine(_workspaceRoot, "packed", destSubDir);
            CopyDirectoryExcludingObj(cached.ProjectDirectory, copyDir);
            Directory.CreateDirectory(packOutDir);

            var destNupkgPath = Path.Combine(packOutDir, expectedNupkgFileName);
            if (File.Exists(cached.NupkgPath))
            {
                File.Copy(cached.NupkgPath, destNupkgPath, overwrite: true);
            }

            var materialized = new PackPluginResult(
                cached.ExitCode,
                cached.CombinedOutput,
                copyDir,
                destNupkgPath);

            if (cached.ExitCode == 0)
            {
                _materializedInWorkspace[cacheKey] = materialized;
            }

            return materialized;
        }
        finally
        {
            materializeLock.Release();
        }
    }

    public async Task<CommandRunResult> BuildInlinePluginAsync(
        string projectName,
        string sourceCode,
        string? extraAssemblyReference = null)
    {
        var projectDir = Path.Combine(_workspaceRoot, "invalid-plugins", projectName);
        Directory.CreateDirectory(projectDir);

        var extraRefXml = string.IsNullOrWhiteSpace(extraAssemblyReference)
            ? string.Empty
            : $"  <ItemGroup>\n    <Reference Include=\"{System.Security.SecurityElement.Escape(Path.GetFileNameWithoutExtension(extraAssemblyReference))}\">\n      <HintPath>{System.Security.SecurityElement.Escape(extraAssemblyReference)}</HintPath>\n    </Reference>\n  </ItemGroup>";

        var csproj = $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <PackageId>DotRack.Invalid.{projectName}</PackageId>
                <Version>1.0.0</Version>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="DotRack.Sdk" />
              </ItemGroup>
            {extraRefXml}
            </Project>
            """;

        var csprojPath = Path.Combine(projectDir, $"{projectName}.csproj");
        await File.WriteAllTextAsync(csprojPath, csproj, Encoding.UTF8).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(projectDir, "Plugin.cs"), sourceCode, Encoding.UTF8).ConfigureAwait(false);

        return await RunDotnetThrottledAsync(
            [
                "build",
                csprojPath,
                "-c", "Release",
                "--configfile", _nugetConfigPath,
                "-m:1",
                "-nr:false",
            ],
            projectDir).ConfigureAwait(false);
    }

    public static async Task<CommandRunResult> RunDotnetThrottledAsync(IReadOnlyList<string> args, string workingDirectory)
    {
        await SubprocessGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await RunDotnetAsync(args, workingDirectory).ConfigureAwait(false);
        }
        finally
        {
            SubprocessGate.Release();
        }
    }

    private static async Task<CommandRunResult> RunDotnetAsync(IReadOnlyList<string> args, string workingDirectory)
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

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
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
        var combined = string.IsNullOrEmpty(stderr) ? stdout : $"{stdout}\n{stderr}";
        return new CommandRunResult(process.ExitCode, combined);
    }

    private static async Task WriteNuGetConfigAsync(
        string nugetConfigPath,
        string globalPackagesDir,
        string feedDir,
        string fallbackSection)
    {
        var nugetConfig = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{System.Security.SecurityElement.Escape(globalPackagesDir)}" />
              </config>
              <packageSources>
                <clear />
                <add key="LocalSdkFeed" value="{System.Security.SecurityElement.Escape(feedDir)}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            {fallbackSection}
            </configuration>
            """;
        await File.WriteAllTextAsync(nugetConfigPath, nugetConfig, Encoding.UTF8).ConfigureAwait(false);
    }

    private async Task WriteTestPluginPropsAsync(string targetWorkspaceRoot, string sdkVersion)
    {
        var repoRootBuildProps = Path.Combine(RepoRoot, "Directory.Build.props");
        var repoRootPackagesProps = Path.Combine(RepoRoot, "Directory.Packages.props");

        var testPluginsBuildProps = $"""
            <Project>
              <Import Project="{System.Security.SecurityElement.Escape(repoRootBuildProps)}" />
              <PropertyGroup>
                <IncludeInternalsVisibleTo>false</IncludeInternalsVisibleTo>
                <IsPackable>true</IsPackable>
                <Authors>DotRack Test Suite</Authors>
              </PropertyGroup>
            </Project>
            """;
        await File.WriteAllTextAsync(Path.Combine(targetWorkspaceRoot, "Directory.Build.props"), testPluginsBuildProps, Encoding.UTF8).ConfigureAwait(false);

        var testPluginsPackagesProps = $"""
            <Project>
              <Import Project="{System.Security.SecurityElement.Escape(repoRootPackagesProps)}" />
              <ItemGroup>
                <PackageVersion Include="DotRack.Sdk" Version="{sdkVersion}" />
              </ItemGroup>
            </Project>
            """;
        await File.WriteAllTextAsync(Path.Combine(targetWorkspaceRoot, "Directory.Packages.props"), testPluginsPackagesProps, Encoding.UTF8).ConfigureAwait(false);
    }

    private static void CopyDirectoryExcludingObj(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(subDir);
            if (string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectoryExcludingObj(subDir, Path.Combine(destinationDir, name));
        }
    }

    private static void RegisterProcessExitCleanup()
    {
        if (Interlocked.Exchange(ref s_processExitRegistered, 1) != 0)
        {
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            var dir = s_sharedWorkspaceRoot;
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

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotRack.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate DotRack.sln above test output directory.");
    }
}

public sealed record CommandRunResult(int ExitCode, string CombinedOutput);

public sealed record PackPluginResult(
    int ExitCode,
    string CombinedOutput,
    string ProjectDirectory,
    string NupkgPath);
