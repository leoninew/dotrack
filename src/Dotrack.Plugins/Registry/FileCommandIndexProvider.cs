using Dotrack.Abstractions.Host;

namespace Dotrack.Plugins.Registry;

/// <summary>
/// File-backed <see cref="ICommandIndexProvider"/> reading Stage 1 top-level command routes
/// from <c>&lt;DataDir&gt;/command-index.json</c> merged with read-only bundled plugins
/// without loading any plugin assemblies.
/// </summary>
public sealed class FileCommandIndexProvider : ICommandIndexProvider
{
    private readonly PluginRegistryStore _store;
    private readonly string? _bundledPluginsDirectory;

    /// <summary>Initializes a new instance of the <see cref="FileCommandIndexProvider"/> class.</summary>
    public FileCommandIndexProvider(
        PluginRegistryStore? store = null,
        string? bundledPluginsDirectory = null)
    {
        _store = store ?? new PluginRegistryStore();
        _bundledPluginsDirectory = string.IsNullOrWhiteSpace(bundledPluginsDirectory)
            ? null
            : bundledPluginsDirectory.Trim();
    }

    /// <inheritdoc />
    public IReadOnlyList<CommandIndexEntry> GetEntries(IHostPaths paths)
    {
        return GetEntries(paths, _bundledPluginsDirectory, hostApiVersion: null, out _);
    }

    /// <summary>
    /// Reads Stage 1 top-level command routes merged with bundled plugins from <paramref name="bundledPluginsDirectory"/>,
    /// returning any duplicate bundled plugin identifier warnings without persisting bundled entries.
    /// </summary>
    public IReadOnlyList<CommandIndexEntry> GetEntries(
        IHostPaths paths,
        string? bundledPluginsDirectory,
        HostApiVersion? hostApiVersion,
        out IReadOnlyList<string> duplicateWarnings)
    {
        ArgumentNullException.ThrowIfNull(paths);
        duplicateWarnings = [];

        IReadOnlyList<CommandIndexEntry> userEntries = LoadUserEntries(paths);

        if (string.IsNullOrWhiteSpace(bundledPluginsDirectory))
        {
            return userEntries;
        }

        var discovered = BundledPluginDiscovery.Discover(bundledPluginsDirectory, hostApiVersion);
        duplicateWarnings = discovered.DuplicateWarnings;

        if (discovered.Plugins.Count == 0)
        {
            return userEntries;
        }

        // Load user plugin entries so we apply the exact same precedence rule as PluginRegistryStore:
        // disabled/linked/equal-or-newer user overrides shadow bundled plugins, while a strictly newer healthy
        // bundled plugin supersedes an older installed user plugin cleanly in Stage 1.
        var userPluginsById = new Dictionary<string, PluginRegistryEntry>(StringComparer.OrdinalIgnoreCase);
        var registryPath = PluginDirectoryLayout.GetRegistryFilePath(paths);
        if (File.Exists(registryPath))
        {
            try
            {
                var userRegistry = _store.LoadRegistry(paths);
                foreach (var entry in userRegistry.Plugins)
                {
                    userPluginsById[entry.Id] = entry;
                }
            }
            catch (Exception ex) when (ex is PluginRegistryException or IOException)
            {
                // Keep userEntries fallback; doctor will diagnose malformed plugins.json.
            }
        }

        var supersededUserIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bundled in discovered.Plugins)
        {
            if (userPluginsById.TryGetValue(bundled.Id, out var userEntry) &&
                PluginRegistryStore.ShouldBundledPrecedeUser(userEntry, bundled))
            {
                supersededUserIds.Add(bundled.Id);
            }
        }

        var merged = new List<CommandIndexEntry>(
            supersededUserIds.Count == 0
                ? userEntries
                : userEntries.Where(e => !supersededUserIds.Contains(e.PluginId)));
        var claimedTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in merged)
        {
            claimedTokens.Add(entry.Name);
            if (entry.Aliases is not null)
            {
                foreach (var alias in entry.Aliases)
                {
                    if (!string.IsNullOrWhiteSpace(alias))
                    {
                        claimedTokens.Add(alias);
                    }
                }
            }
        }

        foreach (var bundled in discovered.Plugins.OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase))
        {
            if ((userPluginsById.ContainsKey(bundled.Id) && !supersededUserIds.Contains(bundled.Id)) ||
                !bundled.Enabled ||
                bundled.Status == PluginStatus.Degraded)
            {
                continue;
            }

            foreach (var cmd in bundled.Commands.OrderBy(static c => c.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(cmd.Name))
                {
                    continue;
                }

                var trimmedName = cmd.Name.Trim();
                if (ReservedHostCommands.IsReserved(trimmedName) || !claimedTokens.Add(trimmedName))
                {
                    continue;
                }

                var acceptedAliases = new List<string>();
                if (cmd.Aliases is { Count: > 0 })
                {
                    foreach (var rawAlias in cmd.Aliases)
                    {
                        if (string.IsNullOrWhiteSpace(rawAlias))
                        {
                            continue;
                        }

                        var alias = rawAlias.Trim();
                        if (!ReservedHostCommands.IsReserved(alias) && claimedTokens.Add(alias))
                        {
                            acceptedAliases.Add(alias);
                        }
                    }
                }

                merged.Add(new CommandIndexEntry(
                    trimmedName,
                    bundled.Id,
                    cmd.Description,
                    acceptedAliases));
            }
        }

        return merged;
    }

    private IReadOnlyList<CommandIndexEntry> LoadUserEntries(IHostPaths paths)
    {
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
