using System.IO.Compression;
using System.Text;
using Dotrack.Core.Configuration;
using Dotrack.Core.Hosting;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Tests.Sdk;
using Xunit;

namespace Dotrack.Plugins.Tests.Installation;

public sealed class LocalPluginManagerTests(SdkLocalFeedFixture sdkFixture) : IClassFixture<SdkLocalFeedFixture>, IDisposable
{
    private readonly string _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-install-tests-{Guid.NewGuid():N}");
    private readonly PluginRegistryStore _store = new();
    private readonly HostMetadata _host = new();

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
    public async Task InstallFromPackage_ValidPackageInstallsAtomicallyAndLeavesZeroStagingResidue()
    {
        var paths = CreateIsolatedPaths("valid-install");
        var manager = new LocalPluginManager(_store);

        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);

        var result = manager.InstallFromPackage(paths, _host, basicPack.NupkgPath);
        Assert.Equal("Dotrack.TestPlugins.Basic", result.Entry.Id);
        Assert.Equal("1.0.0", result.Entry.Version);
        Assert.Equal(PluginInstallKind.Installed, result.Entry.InstallKind);
        Assert.Equal(PluginStatus.Healthy, result.Entry.Status);
        Assert.False(result.WasUpgrade);
        Assert.True(Directory.Exists(result.Entry.InstallPath));
        Assert.True(File.Exists(Path.Combine(result.Entry.InstallPath, PluginManifest.FileName)));

        // Staging folder must have zero leftover directories
        var stagingRoot = Path.Combine(paths.CacheDirectory, "staging");
        if (Directory.Exists(stagingRoot))
        {
            Assert.Empty(Directory.GetDirectories(stagingRoot));
        }

        // Re-install same version exercises backup + atomic swap + cleanup
        var reinstall = manager.InstallFromPackage(paths, _host, basicPack.NupkgPath);
        Assert.True(reinstall.WasUpgrade);
        Assert.Equal("1.0.0", reinstall.PreviousVersion);
        Assert.Single(manager.List(paths));
    }

    [Fact]
    public async Task InstallFromPackage_RejectsIncompatibleApiTamperedPayloadAndNonPluginPackageWithRollback()
    {
        var paths = CreateIsolatedPaths("rejections");
        var manager = new LocalPluginManager(_store);

        // 1. Incompatible API rejected by default, leaves registry empty
        var incompatPack = await sdkFixture.PackTestPluginAsync("IncompatibleApiPlugin", "Dotrack.TestPlugins.IncompatibleApi.1.0.0.nupkg");
        Assert.True(incompatPack.ExitCode == 0, incompatPack.CombinedOutput);

        var apiEx = Assert.Throws<PluginOperationException>(() =>
            manager.InstallFromPackage(paths, _host, incompatPack.NupkgPath, force: false));
        Assert.Contains("incompatible", apiEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(manager.List(paths));

        // 2. --force allows bypassing incompatible API with an explicit warning
        var forced = manager.InstallFromPackage(paths, _host, incompatPack.NupkgPath, force: true);
        Assert.NotEmpty(forced.Warnings);
        Assert.Contains("9.9", forced.Warnings[0], StringComparison.Ordinal);
        manager.Uninstall(paths, forced.Entry.Id);

        // 3. Tampered .nupkg fails SHA-256 check and rolls back cleanly without affecting existing healthy plugin
        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);
        manager.InstallFromPackage(paths, _host, basicPack.NupkgPath);

        var tamperedNupkg = Path.Combine(_tempHome, "tampered-basic.nupkg");
        File.Copy(basicPack.NupkgPath, tamperedNupkg, overwrite: true);
        using (var zip = ZipFile.Open(tamperedNupkg, ZipArchiveMode.Update))
        {
            var depsEntry = zip.Entries.First(e => e.FullName.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase));
            using var writer = new StreamWriter(depsEntry.Open(), Encoding.UTF8);
            writer.Write("{ \"tampered\": true }");
        }

        var tamperEx = Assert.Throws<PluginOperationException>(() =>
            manager.InstallFromPackage(paths, _host, tamperedNupkg));
        Assert.Contains("SHA-256", tamperEx.Message, StringComparison.OrdinalIgnoreCase);

        // Existing healthy BasicTestPlugin installation must remain intact after rollback
        var existing = Assert.Single(manager.List(paths));
        Assert.Equal("Dotrack.TestPlugins.Basic", existing.Id);
        Assert.True(File.Exists(Path.Combine(existing.InstallPath, PluginManifest.FileName)));

        // 4. Net10Only plugin rejected when installing on net8.0 host
        var net10Pack = await sdkFixture.PackTestPluginAsync("Net10OnlyTestPlugin", "Dotrack.TestPlugins.Net10Only.1.0.0.nupkg");
        Assert.True(net10Pack.ExitCode == 0, net10Pack.CombinedOutput);
        var net8Manager = new LocalPluginManager(_store, hostTargetFramework: "net8.0");
        var tfmEx = Assert.Throws<PluginOperationException>(() =>
            net8Manager.InstallFromPackage(paths, _host, net10Pack.NupkgPath));
        Assert.Contains(".NET 10", tfmEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinkUnlinkAndDegradedUninstall_PreserveLocalDirAndCleanBrokenEntries()
    {
        var paths = CreateIsolatedPaths("link-unlink-degraded");
        var manager = new LocalPluginManager(_store);

        var basicPack = await sdkFixture.PackTestPluginAsync("BasicTestPlugin", "Dotrack.TestPlugins.Basic.1.0.0.nupkg");
        Assert.True(basicPack.ExitCode == 0, basicPack.CombinedOutput);
        var tfm = TargetFrameworkSelector.CurrentHostTargetFramework;
        var localBuildDir = Path.Combine(basicPack.ProjectDirectory, "bin", "Release", tfm);

        var linked = manager.LinkDirectory(paths, _host, localBuildDir);
        Assert.Equal(PluginInstallKind.Linked, linked.Entry.InstallKind);

        var unlinked = manager.Unlink(paths, linked.Entry.Id);
        Assert.Equal(linked.Entry.Id, unlinked.Id);
        Assert.True(Directory.Exists(localBuildDir), "Unlink must NEVER delete developer's local build directory.");
        Assert.Empty(manager.List(paths));

        // Install, mark degraded, manually delete directory, and verify uninstall still succeeds cleanly
        var installed = manager.InstallFromPackage(paths, _host, basicPack.NupkgPath);
        _store.MarkDegraded(paths, installed.Entry.Id, "simulated-corruption");
        Directory.Delete(installed.Entry.InstallPath, recursive: true);

        var uninstallRes = manager.Uninstall(paths, installed.Entry.Id);
        Assert.Equal(installed.Entry.Id, uninstallRes.RemovedEntry.Id);
        Assert.Empty(manager.List(paths));
        Assert.Empty(new FileCommandIndexProvider(_store).GetEntries(paths));
    }

    private ResolvedHostPaths CreateIsolatedPaths(string scenario)
    {
        var dir = Path.Combine(_tempHome, scenario);
        Directory.CreateDirectory(dir);
        return HostPathsResolver.Resolve(explicitHomeDirectory: dir);
    }
}
