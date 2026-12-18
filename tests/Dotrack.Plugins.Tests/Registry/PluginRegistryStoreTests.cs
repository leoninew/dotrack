using Dotrack.Core.Configuration;
using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;
using Xunit;

namespace Dotrack.Plugins.Tests.Registry;

public sealed class PluginRegistryStoreTests : IDisposable
{
    private readonly string _tempHome;
    private readonly ResolvedHostPaths _paths;
    private readonly PluginRegistryStore _store = new();

    public PluginRegistryStoreTests()
    {
        _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-registry-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempHome);
        _paths = HostPathsResolver.Resolve(explicitHomeDirectory: _tempHome);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempHome))
        {
            Directory.Delete(_tempHome, recursive: true);
        }
    }

    [Fact]
    public void RegisterMarkDegradedDisableAndRemove_AtomicallyMaintainRegistryAndCommandIndex()
    {
        var entry = new PluginRegistryEntry
        {
            Id = "Acme.Tools.Deploy",
            Version = "1.0.0",
            InstallKind = PluginInstallKind.Installed,
            InstallPath = PluginDirectoryLayout.GetPluginVersionDirectory(_paths, "Acme.Tools.Deploy", "1.0.0"),
            Enabled = true,
            Status = PluginStatus.Healthy,
            Commands =
            [
                new PluginCommandEntry { Name = "deploy", Aliases = ["dep"], Description = "Deploy app" },
            ],
        };

        _store.RegisterOrUpdatePlugin(_paths, entry);

        // No leftover temp files in DataDirectory
        Assert.Empty(Directory.GetFiles(_paths.DataDirectory, "*.tmp"));

        var indexProvider = new FileCommandIndexProvider(_store);
        var entries = indexProvider.GetEntries(_paths);
        var indexed = Assert.Single(entries);
        Assert.Equal("deploy", indexed.Name);
        Assert.Equal("Acme.Tools.Deploy", indexed.PluginId);
        Assert.Equal(["dep"], indexed.Aliases);

        // Deleting command-index.json self-heals from plugins.json
        File.Delete(PluginDirectoryLayout.GetCommandIndexFilePath(_paths));
        Assert.Single(indexProvider.GetEntries(_paths));
        Assert.True(File.Exists(PluginDirectoryLayout.GetCommandIndexFilePath(_paths)));

        // Disabling removes command routes from command-index.json
        Assert.True(_store.SetEnabled(_paths, "Acme.Tools.Deploy", enabled: false));
        Assert.Empty(indexProvider.GetEntries(_paths));
        var disabledEntry = Assert.Single(_store.LoadRegistry(_paths).Plugins);
        Assert.False(disabledEntry.Enabled);
        Assert.Equal(PluginStatus.Disabled, disabledEntry.Status);

        // Re-enabling restores routes
        Assert.True(_store.SetEnabled(_paths, "Acme.Tools.Deploy", enabled: true));
        Assert.Single(indexProvider.GetEntries(_paths));

        // Marking degraded removes routes and records degradedReason
        Assert.True(_store.MarkDegraded(_paths, "Acme.Tools.Deploy", "incompatible-api: 9.9"));
        Assert.Empty(indexProvider.GetEntries(_paths));
        var degradedEntry = Assert.Single(_store.LoadRegistry(_paths).Plugins);
        Assert.Equal(PluginStatus.Degraded, degradedEntry.Status);
        Assert.Equal("incompatible-api: 9.9", degradedEntry.DegradedReason);

        // Degraded plugin can still be cleanly removed
        Assert.True(_store.RemovePlugin(_paths, "Acme.Tools.Deploy"));
        Assert.Empty(_store.LoadRegistry(_paths).Plugins);
        Assert.Empty(indexProvider.GetEntries(_paths));
    }

    [Fact]
    public void ConflictDetection_BlocksReservedHostCommandsAndEnabledPluginCollisions()
    {
        // Reserved host command name or alias -> blocked
        foreach (var reserved in new[] { "version", "config", "source", "plugin", "doctor", "help" })
        {
            var badHostCollision = new PluginRegistryEntry
            {
                Id = $"Bad.{reserved}",
                Version = "1.0.0",
                InstallPath = _tempHome,
                Enabled = true,
                Status = PluginStatus.Healthy,
                Commands = [new PluginCommandEntry { Name = reserved }],
            };

            var ex = Assert.Throws<PluginCommandConflictException>(() => _store.RegisterOrUpdatePlugin(_paths, badHostCollision));
            Assert.Equal("host", ex.ExistingOwner);
            Assert.Equal(reserved, ex.ConflictingToken);
        }

        // Register first plugin with command "hello" + alias "hi"
        _store.RegisterOrUpdatePlugin(_paths, new PluginRegistryEntry
        {
            Id = "Plugin.Alpha",
            Version = "1.0.0",
            InstallPath = _tempHome,
            Enabled = true,
            Status = PluginStatus.Healthy,
            Commands = [new PluginCommandEntry { Name = "hello", Aliases = ["hi"] }],
        });

        // Second plugin colliding on alias "hi" -> blocked
        var collider = new PluginRegistryEntry
        {
            Id = "Plugin.Beta",
            Version = "1.0.0",
            InstallPath = _tempHome,
            Enabled = true,
            Status = PluginStatus.Healthy,
            Commands = [new PluginCommandEntry { Name = "hi" }],
        };

        var conflictEx = Assert.Throws<PluginCommandConflictException>(() => _store.RegisterOrUpdatePlugin(_paths, collider));
        Assert.Equal("Plugin.Alpha", conflictEx.ExistingOwner);
        Assert.Equal("hi", conflictEx.ConflictingToken);

        // If Alpha is disabled, Beta can be registered; re-enabling Alpha then fails due to Beta
        _store.SetEnabled(_paths, "Plugin.Alpha", enabled: false);
        _store.RegisterOrUpdatePlugin(_paths, collider);
        Assert.Throws<PluginCommandConflictException>(() => _store.SetEnabled(_paths, "Plugin.Alpha", enabled: true));
    }

    [Theory]
    [InlineData("../escape", "1.0.0")]
    [InlineData("Acme/Bad", "1.0.0")]
    [InlineData("Acme.Valid", "..\\1.0.0")]
    [InlineData("   ", "1.0.0")]
    public void PluginDirectoryLayout_RejectsPathTraversalSegments(string pluginId, string version)
    {
        Assert.Throws<ArgumentException>(() => PluginDirectoryLayout.GetPluginVersionDirectory(_paths, pluginId, version));
    }
}
