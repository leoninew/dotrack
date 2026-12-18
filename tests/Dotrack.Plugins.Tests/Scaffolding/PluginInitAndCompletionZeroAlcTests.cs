using System.Runtime.Loader;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Core.Hosting;
using Dotrack.Plugins.Commands;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Loading;
using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Scaffolding;
using Dotrack.Plugins.Tests.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dotrack.Plugins.Tests.Scaffolding;

public sealed class PluginInitAndCompletionZeroAlcTests(SdkLocalFeedFixture sdkFixture)
    : IClassFixture<SdkLocalFeedFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t11-scaffold-{Guid.NewGuid():N}");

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
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public void PluginScaffoldOptions_DefaultSdkVersion_MatchesCurrentHostVersion()
    {
        var hostVersion = new Dotrack.Core.Hosting.HostMetadata().Version;
        Assert.False(string.IsNullOrWhiteSpace(hostVersion));
        Assert.Equal(hostVersion, PluginScaffoldOptions.DefaultSdkVersion);
    }

    [Fact]
    public async Task PluginInit_ScaffoldsBuildsPacksInstallsAndExecutesDualTargetPlugin()
    {
        var homeDir = Path.Combine(_tempRoot, "home");
        var projectDir = Path.Combine(_tempRoot, "Acme.DemoPlugin");
        var packOutDir = Path.Combine(_tempRoot, "packed");
        Directory.CreateDirectory(homeDir);
        Directory.CreateDirectory(packOutDir);

        // Locate the local SDK feed + test SDK version created by SdkLocalFeedFixture
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);
        var sdkFixtureRoot = Path.GetFullPath(Path.Combine(basicPack.ProjectDirectory, "..", ".."));
        var nugetConfigPath = sdkFixture.NuGetConfigPath;
        var localFeedDir = Path.Combine(sdkFixtureRoot, "feed");
        var sdkNupkg = Directory.GetFiles(localFeedDir, "Dotrack.Sdk.*.nupkg").Single();
        var sdkFileName = Path.GetFileNameWithoutExtension(sdkNupkg);
        var sdkVersion = sdkFileName["Dotrack.Sdk.".Length..];

        // 1. Run `plugin init` via DotrackHostBuilder
        var initRes = await RunHostAsync(
            homeDir,
            [
                "plugin", "init", "Acme.DemoPlugin",
                "--dir", projectDir,
                "--command", "demo-greet",
                "--sdk-version", sdkVersion,
                "--output", "json",
            ]);
        Assert.Equal(ExitCodes.Success, initRes.ExitCode);
        using (var doc = JsonDocument.Parse(initRes.Stdout))
        {
            Assert.Equal("Acme.DemoPlugin", doc.RootElement.GetProperty("projectName").GetString());
            Assert.Equal("demo-greet", doc.RootElement.GetProperty("commandName").GetString());
            Assert.Equal(4, doc.RootElement.GetProperty("files").GetArrayLength());
        }

        // Refuse overwrite without --force; allow with --force
        var overwriteBlocked = await RunHostAsync(homeDir, ["plugin", "init", "Acme.DemoPlugin", "--dir", projectDir]);
        Assert.Equal(ExitCodes.RuntimeError, overwriteBlocked.ExitCode);
        Assert.Contains("--force", overwriteBlocked.Stderr, StringComparison.Ordinal);

        var overwriteForced = await RunHostAsync(
            homeDir,
            ["plugin", "init", "Acme.DemoPlugin", "--dir", projectDir, "--command", "demo-greet", "--sdk-version", sdkVersion, "--force"]);
        Assert.Equal(ExitCodes.Success, overwriteForced.ExitCode);

        // Reject reserved command names (including newly reserved 'completion' and '__complete')
        var reservedBlocked = await RunHostAsync(
            homeDir,
            ["plugin", "init", "Acme.BadPlugin", "--dir", Path.Combine(_tempRoot, "bad"), "--command", "completion"]);
        Assert.Equal(ExitCodes.RuntimeError, reservedBlocked.ExitCode);
        Assert.Contains("reserved", reservedBlocked.Stderr, StringComparison.OrdinalIgnoreCase);

        // 2. Run real `dotnet pack` on the scaffolded project against the local SDK feed
        var csprojPath = Path.Combine(projectDir, "Acme.DemoPlugin.csproj");
        var packRes = await SdkLocalFeedFixture.RunDotnetThrottledAsync(
            ["pack", csprojPath, "-c", "Release", "-o", packOutDir, "--configfile", nugetConfigPath, "-m:1", "-nr:false"],
            projectDir);
        Assert.True(packRes.ExitCode == 0, $"Scaffolded plugin pack failed:\n{packRes.CombinedOutput}");
        Assert.DoesNotContain("missing a readme", packRes.CombinedOutput, StringComparison.OrdinalIgnoreCase);

        var packedNupkg = Path.Combine(packOutDir, "Acme.DemoPlugin.0.1.0.nupkg");
        Assert.True(File.Exists(packedNupkg), $"Expected '{packedNupkg}' to exist.");
        using (var archive = System.IO.Compression.ZipFile.OpenRead(packedNupkg))
        {
            Assert.NotNull(archive.GetEntry("README.md"));
        }

        // 3. Install & run the scaffolded plugin command through IsolatedPluginRuntime
        var registryStore = new PluginRegistryStore();
        var localManager = new LocalPluginManager(registryStore);
        var host = new Dotrack.Core.Hosting.HostMetadata
        {
            ApplicationName = "Dotrack",
            CommandName = "dotrack",
            EnvironmentVariablePrefix = "DOTRACK_",
            Version = "0.1.0",
        };
        var paths = Dotrack.Core.Configuration.HostPathsResolver.Resolve(explicitHomeDirectory: homeDir);
        localManager.InstallFromPackage(paths, host, packedNupkg);

        var runtime = new IsolatedPluginRuntime(registryStore);
        var execRes = await RunHostAsync(
            homeDir,
            ["demo-greet", "Scaffold", "--greeting", "Welcome", "--output", "json"],
            runtime);
        Assert.Equal(ExitCodes.Success, execRes.ExitCode);
        using (var doc = JsonDocument.Parse(execRes.Stdout))
        {
            Assert.Equal("Welcome, Scaffold!", doc.RootElement.GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task Completion_SuggestsInstalledPluginCommandsAndAliases_WithZeroPluginAlcLoaded()
    {
        var pack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(pack.ExitCode == 0, pack.CombinedOutput);

        var homeDir = Path.Combine(_tempRoot, "completion-home");
        Directory.CreateDirectory(homeDir);
        var paths = Dotrack.Core.Configuration.HostPathsResolver.Resolve(explicitHomeDirectory: homeDir);
        var registryStore = new PluginRegistryStore();
        var localManager = new LocalPluginManager(registryStore);
        localManager.InstallFromPackage(paths, new Dotrack.Core.Hosting.HostMetadata(), pack.NupkgPath);

        var runtime = new IsolatedPluginRuntime(registryStore);

        // 1. Dynamic completion via __complete suggests plugin command 'hello' with ZERO ALC loaded
        var completeRes = await RunHostAsync(homeDir, ["__complete", "--line", "dotrack hel"], runtime);
        Assert.Equal(ExitCodes.Success, completeRes.ExitCode);
        Assert.Contains("hello", completeRes.Stdout, StringComparison.Ordinal);
        Assert.Empty(runtime.LoadedPluginIds);
        AssertNoPluginAlcLoadedFrom(homeDir);

        // 2. completion suggest also suggests plugin alias 'hi' with ZERO ALC loaded
        var suggestRes = await RunHostAsync(homeDir, ["completion", "suggest", "--line", "dotrack h"], runtime);
        Assert.Equal(ExitCodes.Success, suggestRes.ExitCode);
        Assert.Contains("hello", suggestRes.Stdout, StringComparison.Ordinal);
        Assert.Contains("hi", suggestRes.Stdout, StringComparison.Ordinal);
        Assert.Empty(runtime.LoadedPluginIds);
        AssertNoPluginAlcLoadedFrom(homeDir);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunHostAsync(
        string homeDir,
        string[] args,
        IsolatedPluginRuntime? runtime = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var registryStore = new PluginRegistryStore();
        var scaffolder = new PluginScaffolder();

        var builder = new DotrackHostBuilder()
            .UseApplicationName("Dotrack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            .UseVersion("0.1.0")
            .UseHomeDirectory(homeDir)
            .UseEnvironmentVariables(new Dictionary<string, string?>())
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton(registryStore);
                services.AddSingleton(scaffolder);
            })
            .ConfigureCommands(commands =>
            {
                commands
                    .AddCommand<PluginCommand>()
                    .AddCommand<PluginInitCommand>();
            });

        if (runtime is not null)
        {
            builder.AddPluginBootstrapHook(ctx =>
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
                    new PluginHostOptions(),
                    ctx.StandardError,
                    ctx.Stage0.FirstCommandToken,
                    registerPlaceholderCommand: entry => ctx.Commands.AddPlaceholderCommand(
                        entry.Name,
                        entry.Description,
                        entry.Aliases,
                        entry.PluginId),
                    pluginBuilder: pluginBuilder,
                    removePlaceholderCommand: name => ctx.Commands.RemovePlaceholderCommand(name),
                    commitPluginRegistration: pluginBuilder.Commit));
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
}
