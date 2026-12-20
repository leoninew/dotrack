using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Diagnostics;

/// <summary>
/// Validates <c>&lt;DataDir&gt;/command-index.json</c> consistency against enabled healthy plugin manifests,
/// detecting missing indexes, drift, orphan entries, reserved host command collisions, and cross-plugin conflicts.
/// </summary>
public sealed class CommandIndexDoctorCheck(
    PluginRegistryStore? registryStore = null,
    string? bundledPluginsDirectory = null) : IDoctorCheck
{
    private readonly PluginRegistryStore _registryStore = registryStore ?? new PluginRegistryStore();
    private readonly string? _bundledPluginsDirectory = string.IsNullOrWhiteSpace(bundledPluginsDirectory)
        ? null
        : bundledPluginsDirectory.Trim();

    /// <inheritdoc />
    public string Category => "command-index";

    /// <inheritdoc />
    public Task<IReadOnlyList<DoctorCheckResult>> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<DoctorCheckResult>();
        var indexPath = PluginDirectoryLayout.GetCommandIndexFilePath(context.Paths);
        var registryPath = PluginDirectoryLayout.GetRegistryFilePath(context.Paths);
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["path"] = indexPath,
        };

        PluginRegistryDocument registry;
        if (!File.Exists(registryPath))
        {
            registry = new PluginRegistryDocument();
        }
        else
        {
            try
            {
                registry = _registryStore.LoadRegistry(context.Paths);
            }
            catch (Exception ex) when (ex is PluginRegistryException or IOException)
            {
                results.Add(new DoctorCheckResult(
                    Category,
                    "command-index.consistency",
                    DoctorCheckStatus.Fail,
                    $"Cannot verify command index because plugin registry is corrupted: {ex.Message}",
                    Remediation: $"Repair '{registryPath}' first.",
                    Details: details));
                return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
            }
        }

        // Compute expected active commands from enabled + healthy plugins (preferring on-disk manifest if valid).
        var expectedEntries = new List<CommandIndexEntry>();
        var activePlugins = registry.Plugins
            .Where(static p => p.Enabled && p.Status == PluginStatus.Healthy)
            .OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var conflicts = new List<string>();
        var claimedTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Pre-populate tokens from unshadowed healthy bundled plugins so user/bundled conflicts are reported,
        // without expecting bundled plugin routes to be persisted in command-index.json.
        if (!string.IsNullOrWhiteSpace(_bundledPluginsDirectory))
        {
            var userIds = new HashSet<string>(registry.Plugins.Select(static p => p.Id), StringComparer.OrdinalIgnoreCase);
            var discoveredBundled = BundledPluginDiscovery.Discover(_bundledPluginsDirectory, context.Host.HostApiVersion);
            foreach (var bundled in discoveredBundled.Plugins)
            {
                if (userIds.Contains(bundled.Id) || !bundled.Enabled || bundled.Status != PluginStatus.Healthy)
                {
                    continue;
                }

                foreach (var cmd in bundled.Commands)
                {
                    foreach (var token in cmd.Aliases.Prepend(cmd.Name))
                    {
                        if (ReservedHostCommands.IsReserved(token))
                        {
                            conflicts.Add($"bundled plugin '{bundled.Id}' declares reserved host command '{token}'");
                        }
                        else if (claimedTokens.TryGetValue(token, out var owner) &&
                                 !string.Equals(owner, bundled.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            conflicts.Add($"command '{token}' conflicts between bundled plugins '{owner}' and '{bundled.Id}'");
                        }
                        else
                        {
                            claimedTokens[token] = bundled.Id;
                        }
                    }
                }
            }
        }

        foreach (var plugin in activePlugins)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<PluginCommandEntry> commands = plugin.Commands;
            if (!string.IsNullOrWhiteSpace(plugin.InstallPath))
            {
                var manifestPath = Path.Combine(plugin.InstallPath, PluginManifest.FileName);
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        var manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
                        commands = manifest.Commands;
                    }
                    catch (Exception ex) when (ex is ManifestException or IOException)
                    {
                        // Corrupt manifest is already reported by PluginsIntegrityDoctorCheck; fall back to registry summary.
                    }
                }
            }

            foreach (var cmd in commands)
            {
                expectedEntries.Add(new CommandIndexEntry(
                    cmd.Name,
                    plugin.Id,
                    cmd.Description,
                    cmd.Aliases.ToArray()));

                foreach (var token in cmd.Aliases.Prepend(cmd.Name))
                {
                    if (ReservedHostCommands.IsReserved(token))
                    {
                        conflicts.Add($"plugin '{plugin.Id}' declares reserved host command '{token}'");
                    }
                    else if (claimedTokens.TryGetValue(token, out var owner) &&
                             !string.Equals(owner, plugin.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        conflicts.Add($"command '{token}' conflicts between plugins '{owner}' and '{plugin.Id}'");
                    }
                    else
                    {
                        claimedTokens[token] = plugin.Id;
                    }
                }
            }
        }

        if (conflicts.Count > 0)
        {
            results.Add(new DoctorCheckResult(
                Category,
                "command-index.conflicts",
                DoctorCheckStatus.Fail,
                $"Top-level command conflict(s) detected: {string.Join("; ", conflicts)}.",
                Remediation: $"Disable or uninstall one of the conflicting plugins via '{context.Host.CommandName} --no-plugin plugin disable <id>'.",
                Details: details));
        }

        // Load actual command-index.json.
        CommandIndexDocument? indexDoc;
        try
        {
            indexDoc = _registryStore.LoadCommandIndex(context.Paths);
        }
        catch (Exception ex) when (ex is PluginRegistryException or IOException)
        {
            results.Add(new DoctorCheckResult(
                Category,
                "command-index.consistency",
                DoctorCheckStatus.Fail,
                $"Command index '{indexPath}' is corrupted: {ex.Message}",
                Remediation: $"Rebuild the index by disabling and re-enabling a plugin or reinstalling affected plugins.",
                Details: details));
            return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
        }

        if (indexDoc is null)
        {
            if (expectedEntries.Count == 0)
            {
                results.Add(new DoctorCheckResult(
                    Category,
                    "command-index.consistency",
                    DoctorCheckStatus.Pass,
                    "No active plugin commands; command-index.json is not required.",
                    Details: details));
            }
            else
            {
                results.Add(new DoctorCheckResult(
                    Category,
                    "command-index.consistency",
                    DoctorCheckStatus.Fail,
                    $"Command index '{indexPath}' is missing while {expectedEntries.Count} active plugin command(s) are expected.",
                    Remediation: $"Run '{context.Host.CommandName} --no-plugin plugin enable <id>' to rebuild command-index.json.",
                    Details: details));
            }

            return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
        }

        var driftIssues = new List<string>();
        var activePluginIds = new HashSet<string>(activePlugins.Select(static p => p.Id), StringComparer.OrdinalIgnoreCase);

        // Detect orphans, reserved collisions, or duplicates in actual command-index.json.
        var actualByKey = new Dictionary<string, CommandIndexEntry>(StringComparer.OrdinalIgnoreCase);
        var actualTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var actual in indexDoc.Commands)
        {
            if (!activePluginIds.Contains(actual.PluginId))
            {
                driftIssues.Add($"orphan route '{actual.Name}' references inactive/missing plugin '{actual.PluginId}'");
            }

            if (ReservedHostCommands.IsReserved(actual.Name))
            {
                driftIssues.Add($"indexed command '{actual.Name}' collides with reserved host command");
            }

            if (!actualTokens.Add(actual.Name))
            {
                driftIssues.Add($"duplicate indexed command '{actual.Name}'");
            }

            foreach (var alias in actual.Aliases ?? [])
            {
                if (!actualTokens.Add(alias))
                {
                    driftIssues.Add($"duplicate indexed command alias '{alias}'");
                }
            }

            var key = $"{actual.PluginId}::{actual.Name}";
            actualByKey[key] = actual;
        }

        // Detect missing or drifted expected routes.
        var expectedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var expected in expectedEntries)
        {
            var key = $"{expected.PluginId}::{expected.Name}";
            expectedKeys.Add(key);
            if (!actualByKey.TryGetValue(key, out var actual))
            {
                driftIssues.Add($"missing indexed route '{expected.Name}' for plugin '{expected.PluginId}'");
                continue;
            }

            var expectedAliases = (expected.Aliases ?? []).OrderBy(static a => a, StringComparer.OrdinalIgnoreCase).ToArray();
            var actualAliases = (actual.Aliases ?? []).OrderBy(static a => a, StringComparer.OrdinalIgnoreCase).ToArray();
            if (!expectedAliases.SequenceEqual(actualAliases, StringComparer.OrdinalIgnoreCase))
            {
                driftIssues.Add($"aliases drifted for command '{expected.Name}' of plugin '{expected.PluginId}'");
            }
        }

        // Detect extra routes for active plugins not declared in their manifests.
        foreach (var actual in indexDoc.Commands)
        {
            var key = $"{actual.PluginId}::{actual.Name}";
            if (activePluginIds.Contains(actual.PluginId) && !expectedKeys.Contains(key))
            {
                driftIssues.Add($"unexpected route '{actual.Name}' in command-index.json for plugin '{actual.PluginId}'");
            }
        }

        if (driftIssues.Count > 0)
        {
            results.Add(new DoctorCheckResult(
                Category,
                "command-index.consistency",
                DoctorCheckStatus.Fail,
                $"Command index '{indexPath}' is out of sync: {string.Join("; ", driftIssues)}.",
                Remediation: $"Re-sync the index via '{context.Host.CommandName} --no-plugin plugin enable <id>' or reinstall the affected plugin.",
                Details: details));
        }
        else
        {
            results.Add(new DoctorCheckResult(
                Category,
                "command-index.consistency",
                DoctorCheckStatus.Pass,
                $"Command index '{indexPath}' matches all {expectedEntries.Count} active plugin command(s).",
                Details: details));
        }

        return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
    }
}
