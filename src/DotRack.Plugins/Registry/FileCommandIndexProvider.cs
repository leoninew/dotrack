using DotRack.Abstractions.Host;

namespace DotRack.Plugins.Registry;

/// <summary>
/// File-backed <see cref="ICommandIndexProvider"/> reading Stage 1 top-level command routes
/// from <c>&lt;DataDir&gt;/command-index.json</c> without loading any plugin assemblies.
/// </summary>
public sealed class FileCommandIndexProvider : ICommandIndexProvider
{
    private readonly PluginRegistryStore _store;

    /// <summary>Initializes a new instance of the <see cref="FileCommandIndexProvider"/> class.</summary>
    public FileCommandIndexProvider(PluginRegistryStore? store = null)
    {
        _store = store ?? new PluginRegistryStore();
    }

    /// <inheritdoc />
    public IReadOnlyList<CommandIndexEntry> GetEntries(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var indexDoc = _store.LoadCommandIndex(paths);
        if (indexDoc is not null)
        {
            return indexDoc.Commands;
        }

        // Self-heal if plugins.json exists while command-index.json was deleted.
        var registryPath = PluginDirectoryLayout.GetRegistryFilePath(paths);
        if (File.Exists(registryPath))
        {
            var registryDoc = _store.LoadRegistry(paths);
            var rebuilt = _store.SaveRegistryAndRebuildIndex(paths, registryDoc);
            return rebuilt.Commands;
        }

        return [];
    }
}
