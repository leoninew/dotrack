using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dotrack.Abstractions.Host;
using Dotrack.Plugins.Manifest;
using NuGet.Versioning;

namespace Dotrack.Plugins.Registry;

/// <summary>
/// Atomically reads and writes <c>&lt;DataDir&gt;/plugins.json</c> and rebuilds <c>&lt;DataDir&gt;/command-index.json</c>
/// with top-level command conflict detection.
/// </summary>
public sealed class PluginRegistryStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    /// <summary>
    /// Loads <c>plugins.json</c>, returning an empty <see cref="PluginRegistryDocument"/> when the file does not exist.
    /// </summary>
    public PluginRegistryDocument LoadRegistry(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var path = PluginDirectoryLayout.GetRegistryFilePath(paths);

        if (!File.Exists(path))
        {
            return new PluginRegistryDocument();
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new PluginRegistryException($"Plugin registry file '{path}' is empty.");
        }

        try
        {
            var doc = JsonSerializer.Deserialize<PluginRegistryDocument>(json, JsonOptions);
            if (doc is null)
            {
                throw new PluginRegistryException($"Plugin registry file '{path}' deserialized to null.");
            }

            doc.Plugins ??= [];
            foreach (var entry in doc.Plugins)
            {
                entry.Commands ??= [];
            }

            return doc;
        }
        catch (JsonException ex)
        {
            throw new PluginRegistryException($"Plugin registry file '{path}' contains malformed JSON: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Loads <c>plugins.json</c> merged with read-only bundled plugins discovered under <paramref name="bundledPluginsDirectory"/>.
    /// Persisted user entries (<see cref="PluginInstallKind.Installed"/> / <see cref="PluginInstallKind.Linked"/>)
    /// always take precedence over bundled plugins with the same identifier.
    /// Never writes bundled plugins to <c>plugins.json</c>.
    /// </summary>
    public PluginRegistryDocument LoadEffectiveRegistry(
        IHostPaths paths,
        string? bundledPluginsDirectory,
        HostApiVersion? hostApiVersion = null)
    {
        return LoadEffectiveRegistryWithWarnings(paths, bundledPluginsDirectory, hostApiVersion).Document;
    }

    /// <summary>
    /// Determines whether a healthy read-only bundled plugin should take precedence over a persisted user entry
    /// with the same identifier:
    /// <list type="bullet">
    ///   <item><description><see cref="PluginInstallKind.Linked"/> always wins (active local developer link).</description></item>
    ///   <item><description>Disabled user entries stay disabled so explicit <c>plugin disable</c> is respected.</description></item>
    ///   <item><description>A healthy bundled plugin with a strictly higher SemVer than an enabled <see cref="PluginInstallKind.Installed"/> user entry wins automatically so upgrading a portable bundle is never silently shadowed by a stale user install.</description></item>
    /// </list>
    /// </summary>
    public static bool ShouldBundledPrecedeUser(PluginRegistryEntry userEntry, PluginRegistryEntry bundledEntry)
    {
        ArgumentNullException.ThrowIfNull(userEntry);
        ArgumentNullException.ThrowIfNull(bundledEntry);

        if (userEntry.InstallKind == PluginInstallKind.Linked || !userEntry.Enabled)
        {
            return false;
        }

        if (!bundledEntry.Enabled || bundledEntry.Status == PluginStatus.Degraded)
        {
            return false;
        }

        return NuGetVersion.TryParse(bundledEntry.Version, out var bundledVersion) &&
               NuGetVersion.TryParse(userEntry.Version, out var userVersion) &&
               bundledVersion > userVersion;
    }

    /// <summary>
    /// Loads <c>plugins.json</c> merged with read-only bundled plugins together with any duplicate-id warnings.
    /// Never writes bundled plugins to <c>plugins.json</c>.
    /// </summary>
    public (PluginRegistryDocument Document, IReadOnlyList<string> DuplicateWarnings) LoadEffectiveRegistryWithWarnings(
        IHostPaths paths,
        string? bundledPluginsDirectory,
        HostApiVersion? hostApiVersion = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var userDocument = LoadRegistry(paths);
        if (string.IsNullOrWhiteSpace(bundledPluginsDirectory))
        {
            return (userDocument, []);
        }

        var discovered = BundledPluginDiscovery.Discover(bundledPluginsDirectory, hostApiVersion);
        if (discovered.Plugins.Count == 0 && discovered.DuplicateWarnings.Count == 0)
        {
            return (userDocument, []);
        }

        var merged = new PluginRegistryDocument
        {
            SchemaVersion = userDocument.SchemaVersion,
            Plugins = [.. userDocument.Plugins],
        };

        var userIndexById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < merged.Plugins.Count; i++)
        {
            userIndexById[merged.Plugins[i].Id] = i;
        }

        foreach (var bundled in discovered.Plugins)
        {
            if (!userIndexById.TryGetValue(bundled.Id, out var userIndex))
            {
                merged.Plugins.Add(bundled);
                continue;
            }

            var userEntry = merged.Plugins[userIndex];
            if (ShouldBundledPrecedeUser(userEntry, bundled))
            {
                bundled.ShadowNotice = $"newer than installed {userEntry.Version}";
                merged.Plugins[userIndex] = bundled;
            }
            else
            {
                userEntry.ShadowNotice = $"overrides bundled {bundled.Version}";
            }
        }

        return (merged, discovered.DuplicateWarnings);
    }

    /// <summary>
    /// Loads <c>command-index.json</c>, returning <see langword="null"/> if the index file does not exist.
    /// </summary>
    public CommandIndexDocument? LoadCommandIndex(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var path = PluginDirectoryLayout.GetCommandIndexFilePath(paths);

        if (!File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new PluginRegistryException($"Command index file '{path}' is empty.");
        }

        try
        {
            var doc = JsonSerializer.Deserialize<CommandIndexDocument>(json, JsonOptions);
            if (doc is null)
            {
                throw new PluginRegistryException($"Command index file '{path}' deserialized to null.");
            }

            doc.Commands ??= [];
            return doc;
        }
        catch (JsonException ex)
        {
            throw new PluginRegistryException($"Command index file '{path}' contains malformed JSON: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Validates that <paramref name="candidateCommands"/> do not collide with reserved host commands
    /// or with any other currently enabled non-degraded plugin in <paramref name="document"/>.
    /// </summary>
    public static void ValidateTopLevelCommandConflicts(
        PluginRegistryDocument document,
        string candidatePluginId,
        IReadOnlyList<PluginCommandEntry> candidateCommands)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidatePluginId);
        ArgumentNullException.ThrowIfNull(candidateCommands);

        // Map all active tokens owned by other enabled, non-degraded plugins.
        var existingOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in document.Plugins)
        {
            if (string.Equals(plugin.Id, candidatePluginId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!plugin.Enabled || plugin.Status == PluginStatus.Degraded)
            {
                continue;
            }

            foreach (var cmd in plugin.Commands)
            {
                AddToken(existingOwners, cmd.Name, plugin.Id);
                if (cmd.Aliases is not null)
                {
                    foreach (var alias in cmd.Aliases)
                    {
                        AddToken(existingOwners, alias, plugin.Id);
                    }
                }
            }
        }

        var candidateSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cmd in candidateCommands)
        {
            var tokens = CollectCommandTokens(cmd);
            foreach (var token in tokens)
            {
                if (ReservedHostCommands.IsReserved(token))
                {
                    throw new PluginCommandConflictException(
                        $"Plugin '{candidatePluginId}' cannot register top-level command or alias '{token}' because it is reserved by the Dotrack host.",
                        candidatePluginId,
                        token,
                        "host");
                }

                if (existingOwners.TryGetValue(token, out var existingPluginId))
                {
                    throw new PluginCommandConflictException(
                        $"Plugin '{candidatePluginId}' top-level command or alias '{token}' conflicts with enabled plugin '{existingPluginId}'.",
                        candidatePluginId,
                        token,
                        existingPluginId);
                }

                if (!candidateSeen.Add(token))
                {
                    throw new PluginCommandConflictException(
                        $"Plugin '{candidatePluginId}' declares duplicate top-level command or alias '{token}'.",
                        candidatePluginId,
                        token,
                        candidatePluginId);
                }
            }
        }
    }

    /// <summary>
    /// Validates conflicts (when enabled and healthy), upserts <paramref name="entry"/> in <c>plugins.json</c>,
    /// and atomically persists both <c>plugins.json</c> and <c>command-index.json</c>.
    /// </summary>
    public PluginRegistryDocument RegisterOrUpdatePlugin(IHostPaths paths, PluginRegistryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Id);

        var document = LoadRegistry(paths);

        if (entry.Enabled && entry.Status != PluginStatus.Degraded)
        {
            ValidateTopLevelCommandConflicts(document, entry.Id, entry.Commands);
        }

        var existingIndex = document.Plugins.FindIndex(p =>
            string.Equals(p.Id, entry.Id, StringComparison.OrdinalIgnoreCase));

        if (existingIndex >= 0)
        {
            document.Plugins[existingIndex] = entry;
        }
        else
        {
            document.Plugins.Add(entry);
        }

        SaveRegistryAndRebuildIndex(paths, document);
        return document;
    }

    /// <summary>
    /// Marks a registered plugin as <see cref="PluginStatus.Degraded"/> with <paramref name="reason"/>
    /// and atomically updates <c>plugins.json</c> and <c>command-index.json</c> (removing its routes).
    /// </summary>
    public bool MarkDegraded(IHostPaths paths, string pluginId, string reason)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var document = LoadRegistry(paths);
        var entry = document.Plugins.FirstOrDefault(p =>
            string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

        if (entry is null)
        {
            return false;
        }

        entry.Status = PluginStatus.Degraded;
        entry.DegradedReason = reason.Trim();

        SaveRegistryAndRebuildIndex(paths, document);
        return true;
    }

    /// <summary>
    /// Enables or disables a registered plugin, checking command conflicts when enabling,
    /// and atomically persists both registry and command index.
    /// </summary>
    public bool SetEnabled(IHostPaths paths, string pluginId, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var document = LoadRegistry(paths);
        var entry = document.Plugins.FirstOrDefault(p =>
            string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

        if (entry is null)
        {
            return false;
        }

        if (enabled)
        {
            ValidateTopLevelCommandConflicts(document, entry.Id, entry.Commands);
            entry.Enabled = true;
            entry.Status = PluginStatus.Healthy;
            entry.DegradedReason = null;
        }
        else
        {
            entry.Enabled = false;
            if (entry.Status != PluginStatus.Degraded)
            {
                entry.Status = PluginStatus.Disabled;
            }
        }

        SaveRegistryAndRebuildIndex(paths, document);
        return true;
    }

    /// <summary>
    /// Removes a plugin entry from <c>plugins.json</c> (even if degraded) and rebuilds <c>command-index.json</c>.
    /// </summary>
    public bool RemovePlugin(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var document = LoadRegistry(paths);
        var removedCount = document.Plugins.RemoveAll(p =>
            string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));

        if (removedCount == 0)
        {
            return false;
        }

        SaveRegistryAndRebuildIndex(paths, document);
        return true;
    }

    /// <summary>
    /// Atomically persists <paramref name="document"/> to <c>plugins.json</c> and rebuilds <c>command-index.json</c>.
    /// </summary>
    public CommandIndexDocument SaveRegistryAndRebuildIndex(IHostPaths paths, PluginRegistryDocument document)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(document);

        var registryPath = PluginDirectoryLayout.GetRegistryFilePath(paths);
        WriteJsonAtomic(registryPath, document);

        var indexDocument = BuildCommandIndex(document);
        var indexPath = PluginDirectoryLayout.GetCommandIndexFilePath(paths);
        WriteJsonAtomic(indexPath, indexDocument);

        return indexDocument;
    }

    /// <summary>
    /// Builds an in-memory <see cref="CommandIndexDocument"/> from <paramref name="document"/>,
    /// including only plugins where <c>Enabled == true</c> and <c>Status != Degraded</c>.
    /// </summary>
    public static CommandIndexDocument BuildCommandIndex(PluginRegistryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var indexedCommands = new List<CommandIndexEntry>();
        foreach (var plugin in document.Plugins.OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase))
        {
            if (!plugin.Enabled || plugin.Status == PluginStatus.Degraded)
            {
                continue;
            }

            foreach (var cmd in plugin.Commands.OrderBy(static c => c.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(cmd.Name))
                {
                    continue;
                }

                indexedCommands.Add(new CommandIndexEntry(
                    cmd.Name.Trim(),
                    plugin.Id,
                    cmd.Description,
                    cmd.Aliases is { Count: > 0 } ? cmd.Aliases.ToArray() : []));
            }
        }

        return new CommandIndexDocument
        {
            SchemaVersion = CommandIndexDocument.CurrentSchemaVersion,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            Commands = indexedCommands,
        };
    }

    private static void WriteJsonAtomic<T>(string targetPath, T payload)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var fileName = Path.GetFileName(targetPath);
        var tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $".{fileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = JsonSerializer.Serialize(payload, JsonOptions) + "\n";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temporary file.
                }
            }
        }
    }

    private static List<string> CollectCommandTokens(PluginCommandEntry command)
    {
        var tokens = new List<string>();
        if (!string.IsNullOrWhiteSpace(command.Name))
        {
            tokens.Add(command.Name.Trim());
        }

        if (command.Aliases is not null)
        {
            foreach (var alias in command.Aliases)
            {
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    tokens.Add(alias.Trim());
                }
            }
        }

        return tokens;
    }

    private static void AddToken(Dictionary<string, string> owners, string? token, string pluginId)
    {
        if (!string.IsNullOrWhiteSpace(token))
        {
            owners[token.Trim()] = pluginId;
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
