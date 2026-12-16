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
    private static string? s_sharedFeedDir;
    private static string? s_sharedSdkVersion;

    private readonly string _feedDir;
    private readonly string _globalPackagesDir;
    private readonly string _nugetConfigPath;
    private string _sdkTestVersion;

    public SdkLocalFeedFixture()
    {
        RepoRoot = FindRepoRoot();
        _sdkTestVersion = $"0.1.0-sdktest.{Guid.NewGuid():N}"[..24];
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

        // Configure isolated globalPackagesFolder + fallback to existing local ~/.nuget/packages so tests stay fast and never pollute user cache.
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var ambientNugetCache = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(userProfile, ".nuget", "packages");

        var fallbackSection = Directory.Exists(ambientNugetCache)
            ? $"  <fallbackPackageFolders>\n    <add key=\"AmbientCache\" value=\"{System.Security.SecurityElement.Escape(ambientNugetCache)}\" />\n  </fallbackPackageFolders>"
            : string.Empty;

        var nugetConfig = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{System.Security.SecurityElement.Escape(_globalPackagesDir)}" />
              </config>
              <packageSources>
                <clear />
                <add key="LocalSdkFeed" value="{System.Security.SecurityElement.Escape(_feedDir)}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            {fallbackSection}
            </configuration>
            """;
        await File.WriteAllTextAsync(_nugetConfigPath, nugetConfig, Encoding.UTF8).ConfigureAwait(false);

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
                var sharedDir = Path.Combine(Path.GetTempPath(), $"dotrack-shared-sdk-feed-{Environment.ProcessId}-{Guid.NewGuid():N}");
                Directory.CreateDirectory(sharedDir);

                await using (await AcquirePackLockAsync().ConfigureAwait(false))
                {
                    var packAbs = await RunDotnetAsync(
                        [
                            "pack",
                            abstractionsProj,
                            "-c", configuration,
                            "--no-restore",
                            "-o", sharedDir,
                            $"-p:PackageVersion={_sdkTestVersion}",
                            $"-p:Version={_sdkTestVersion}",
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
                            "-o", sharedDir,
                            $"-p:PackageVersion={_sdkTestVersion}",
                            $"-p:Version={_sdkTestVersion}",
                            "-nr:false",
                        ],
                        RepoRoot).ConfigureAwait(false);

                    if (packSdk.ExitCode != 0)
                    {
                        throw new InvalidOperationException($"Failed to pack DotRack.Sdk:\n{packSdk.CombinedOutput}");
                    }
                }

                s_sharedFeedDir = sharedDir;
                s_sharedSdkVersion = _sdkTestVersion;
                foreach (var nupkg in Directory.EnumerateFiles(sharedDir, "*.nupkg"))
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
        await File.WriteAllTextAsync(Path.Combine(_workspaceRoot, "Directory.Build.props"), testPluginsBuildProps, Encoding.UTF8).ConfigureAwait(false);

        var testPluginsPackagesProps = $"""
            <Project>
              <Import Project="{System.Security.SecurityElement.Escape(repoRootPackagesProps)}" />
              <ItemGroup>
                <PackageVersion Include="DotRack.Sdk" Version="{_sdkTestVersion}" />
              </ItemGroup>
            </Project>
            """;
        await File.WriteAllTextAsync(Path.Combine(_workspaceRoot, "Directory.Packages.props"), testPluginsPackagesProps, Encoding.UTF8).ConfigureAwait(false);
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

    public async Task<PackPluginResult> PackTestPluginAsync(string pluginFolderName, string expectedNupkgFileName)
    {
        var sourceDir = Path.Combine(RepoRoot, "tests", "TestPlugins", pluginFolderName);
        var copyDir = Path.Combine(_workspaceRoot, "plugins", pluginFolderName);
        var packOutDir = Path.Combine(_workspaceRoot, "packed", pluginFolderName);
        Directory.CreateDirectory(copyDir);
        Directory.CreateDirectory(packOutDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            File.Copy(file, Path.Combine(copyDir, Path.GetFileName(file)), overwrite: true);
        }

        var csprojPath = Path.Combine(copyDir, $"{pluginFolderName}.csproj");
        var res = await RunDotnetAsync(
            [
                "pack",
                csprojPath,
                "-c", "Release",
                "-o", packOutDir,
                "--configfile", _nugetConfigPath,
                "-nr:false",
            ],
            copyDir).ConfigureAwait(false);

        return new PackPluginResult(
            res.ExitCode,
            res.CombinedOutput,
            copyDir,
            Path.Combine(packOutDir, expectedNupkgFileName));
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

        return await RunDotnetAsync(
            [
                "build",
                csprojPath,
                "-c", "Release",
                "--configfile", _nugetConfigPath,
                "-nr:false",
            ],
            projectDir).ConfigureAwait(false);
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

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        var combined = string.IsNullOrEmpty(stderr) ? stdout : $"{stdout}\n{stderr}";
        return new CommandRunResult(process.ExitCode, combined);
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
