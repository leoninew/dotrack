using System.Text.Json;
using DotRack.Abstractions.Commands;
using DotRack.Plugins.Registry;
using Xunit;

namespace DotRack.Plugins.Tests.NuGet;

public sealed class LocalDirectorySourceLifecycleTests(NuGetPluginFeedFixture fixture)
    : IClassFixture<NuGetPluginFeedFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t09-local-{Guid.NewGuid():N}");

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
    public async Task LocalDirectorySource_InstallStablePrereleasePinned_UpgradeSingleAndAll_AndCleanUninstall()
    {
        var homeDir = Path.Combine(_tempRoot, "home");
        var feedDir = Path.Combine(_tempRoot, "local-feed");
        Directory.CreateDirectory(homeDir);
        Directory.CreateDirectory(feedDir);

        // Populate flat local NuGet directory feed with 1.0.0, 1.1.0, and 1.2.0-beta.1
        File.Copy(fixture.BasicV100Nupkg, Path.Combine(feedDir, Path.GetFileName(fixture.BasicV100Nupkg)));
        File.Copy(fixture.BasicV110Nupkg, Path.Combine(feedDir, Path.GetFileName(fixture.BasicV110Nupkg)));
        File.Copy(fixture.BasicV120Beta1Nupkg, Path.Combine(feedDir, Path.GetFileName(fixture.BasicV120Beta1Nupkg)));

        // Disable default nuget.org and add local-feed (completely offline)
        var disableDefault = await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"]);
        Assert.Equal(ExitCodes.Success, disableDefault.ExitCode);

        var addFeed = await NuGetHostTestHarness.RunAsync(homeDir, ["source", "add", "local-feed", feedDir]);
        Assert.Equal(ExitCodes.Success, addFeed.ExitCode);

        // 1. Default install resolves latest STABLE (1.1.0), ignoring 1.2.0-beta.1
        var installStable = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["--no-plugin", "plugin", "install", "DotRack.TestPlugins.Basic", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, installStable.ExitCode);
        using (var doc = JsonDocument.Parse(installStable.Stdout))
        {
            Assert.Equal("DotRack.TestPlugins.Basic", doc.RootElement.GetProperty("id").GetString());
            Assert.Equal("1.1.0", doc.RootElement.GetProperty("version").GetString());
            Assert.Equal("local-feed", doc.RootElement.GetProperty("source").GetString());
        }

        // Verify temporary download file was cleaned up
        var downloadsDir = Path.Combine(homeDir, "cache", "downloads");
        Assert.True(!Directory.Exists(downloadsDir) || Directory.GetFiles(downloadsDir).Length == 0);

        // 2. --prerelease resolves 1.2.0-beta.1
        var installBeta = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.Basic", "--prerelease", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, installBeta.ExitCode);
        using (var doc = JsonDocument.Parse(installBeta.Stdout))
        {
            Assert.Equal("1.2.0-beta.1", doc.RootElement.GetProperty("version").GetString());
            Assert.True(doc.RootElement.GetProperty("wasUpgrade").GetBoolean());
            Assert.Equal("1.1.0", doc.RootElement.GetProperty("previousVersion").GetString());
        }

        // 3. --version 1.0.0 installs exact pinned version
        var installPinned = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.Basic", "--version", "1.0.0", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, installPinned.ExitCode);
        using (var doc = JsonDocument.Parse(installPinned.Stdout))
        {
            Assert.Equal("1.0.0", doc.RootElement.GetProperty("version").GetString());
        }

        // 4. plugin upgrade <id> upgrades 1.0.0 -> 1.1.0 (latest stable)
        var upgradeSingle = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "upgrade", "DotRack.TestPlugins.Basic", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, upgradeSingle.ExitCode);
        using (var doc = JsonDocument.Parse(upgradeSingle.Stdout))
        {
            var item = doc.RootElement.GetProperty("results")[0];
            Assert.Equal("upgraded", item.GetProperty("status").GetString());
            Assert.Equal("1.0.0", item.GetProperty("previousVersion").GetString());
            Assert.Equal("1.1.0", item.GetProperty("newVersion").GetString());
        }

        // 5. Re-running plugin upgrade reports up-to-date
        var upToDate = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "upgrade", "DotRack.TestPlugins.Basic"]);
        Assert.Equal(ExitCodes.Success, upToDate.ExitCode);
        Assert.Contains("already up-to-date", upToDate.Stdout, StringComparison.OrdinalIgnoreCase);

        // 6. Link a second plugin (Refit) + downgrade Basic to 1.0.0, then run plugin upgrade --all
        var linkRefit = await NuGetHostTestHarness.RunAsync(homeDir, ["plugin", "link", fixture.RefitBuildDir]);
        Assert.Equal(ExitCodes.Success, linkRefit.ExitCode);

        var pinBack = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.Basic", "--version", "1.0.0"]);
        Assert.Equal(ExitCodes.Success, pinBack.ExitCode);

        var upgradeAll = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["--no-plugin", "plugin", "upgrade", "--all", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, upgradeAll.ExitCode);
        using (var doc = JsonDocument.Parse(upgradeAll.Stdout))
        {
            var results = doc.RootElement.GetProperty("results");
            Assert.Equal(2, results.GetArrayLength());

            var basicResult = results.EnumerateArray().Single(e => e.GetProperty("pluginId").GetString() == "DotRack.TestPlugins.Basic");
            var refitResult = results.EnumerateArray().Single(e => e.GetProperty("pluginId").GetString() == "DotRack.TestPlugins.RefitAndConflict");

            Assert.Equal("upgraded", basicResult.GetProperty("status").GetString());
            Assert.Equal("1.1.0", basicResult.GetProperty("newVersion").GetString());
            Assert.Equal("skipped-linked", refitResult.GetProperty("status").GetString());
        }

        // 7. Create leftover historical version dir + orphan download cache file, then verify plugin uninstall cleans everything
        var pluginFamilyDir = Path.Combine(homeDir, "data", "plugins", "DotRack.TestPlugins.Basic");
        var staleVersionDir = Path.Combine(pluginFamilyDir, "0.9.0-stale");
        Directory.CreateDirectory(staleVersionDir);
        File.WriteAllText(Path.Combine(staleVersionDir, "stale.txt"), "old");

        Directory.CreateDirectory(downloadsDir);
        var orphanCacheFile = Path.Combine(downloadsDir, "DotRack.TestPlugins.Basic.0.9.0.orphan.nupkg");
        File.WriteAllText(orphanCacheFile, "orphan");

        var uninstall = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "uninstall", "DotRack.TestPlugins.Basic", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, uninstall.ExitCode);
        using (var doc = JsonDocument.Parse(uninstall.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("uninstalled").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("deletedInstallDirectory").GetBoolean());
            Assert.Equal(1, doc.RootElement.GetProperty("cleanedHistoricalDirectories").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("cleanedCacheFiles").GetInt32());
        }

        Assert.False(Directory.Exists(pluginFamilyDir));
        Assert.False(File.Exists(orphanCacheFile));

        // Linked Refit directory must remain untouched
        Assert.True(Directory.Exists(fixture.RefitBuildDir));
    }

    [Fact]
    public async Task PluginUpgradeCommand_InvalidFlagCombinations_ReturnUsageError()
    {
        var homeDir = Path.Combine(_tempRoot, "usage-home");
        Directory.CreateDirectory(homeDir);

        var neither = await NuGetHostTestHarness.RunAsync(homeDir, ["plugin", "upgrade"]);
        Assert.Equal(ExitCodes.UsageError, neither.ExitCode);

        var both = await NuGetHostTestHarness.RunAsync(homeDir, ["plugin", "upgrade", "DotRack.TestPlugins.Basic", "--all"]);
        Assert.Equal(ExitCodes.UsageError, both.ExitCode);

        var allWithVersion = await NuGetHostTestHarness.RunAsync(homeDir, ["plugin", "upgrade", "--all", "--version", "1.0.0"]);
        Assert.Equal(ExitCodes.UsageError, allWithVersion.ExitCode);
    }

    [Fact]
    public async Task LocalDirectorySource_PrereleaseOnlyPackage_GuidesUserToPassPrereleaseFlag()
    {
        var homeDir = Path.Combine(_tempRoot, "pre-home");
        var feedDir = Path.Combine(_tempRoot, "pre-feed");
        Directory.CreateDirectory(homeDir);
        Directory.CreateDirectory(feedDir);

        File.Copy(fixture.RefitV120Beta1Nupkg, Path.Combine(feedDir, Path.GetFileName(fixture.RefitV120Beta1Nupkg)));

        var failed = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.RefitAndConflict", "--source", feedDir]);
        Assert.Equal(ExitCodes.RuntimeError, failed.ExitCode);
        Assert.Contains("--prerelease", failed.Stderr, StringComparison.Ordinal);

        var succeeded = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.RefitAndConflict", "--source", feedDir, "--prerelease", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, succeeded.ExitCode);
        using var doc = JsonDocument.Parse(succeeded.Stdout);
        Assert.Equal("1.2.0-beta.1", doc.RootElement.GetProperty("version").GetString());

        // Confirm registry persisted clean entry
        var registryStore = new PluginRegistryStore();
        var registry = registryStore.LoadRegistry(
            DotRack.Core.Configuration.HostPathsResolver.Resolve(explicitHomeDirectory: homeDir));
        Assert.Single(registry.Plugins, p => p.Id == "DotRack.TestPlugins.RefitAndConflict");
    }
}
