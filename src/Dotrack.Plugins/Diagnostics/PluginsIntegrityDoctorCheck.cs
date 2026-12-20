using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Diagnostics;

/// <summary>
/// Performs read-only validation of <c>&lt;DataDir&gt;/plugins.json</c>, install directories, <c>dotrack-plugin.json</c>
/// Schema v1, <c>hostApiVersion</c> / target framework compatibility, SHA-256 payload integrity, and <c>degraded</c> status
/// without creating any <see cref="System.Runtime.Loader.AssemblyLoadContext"/>.
/// </summary>
public sealed class PluginsIntegrityDoctorCheck(
    PluginRegistryStore? registryStore = null,
    string? bundledPluginsDirectory = null) : IDoctorCheck
{
    private readonly PluginRegistryStore _registryStore = registryStore ?? new PluginRegistryStore();
    private readonly string? _bundledPluginsDirectory = string.IsNullOrWhiteSpace(bundledPluginsDirectory)
        ? null
        : bundledPluginsDirectory.Trim();

    /// <inheritdoc />
    public string Category => "plugins";

    /// <inheritdoc />
    public Task<IReadOnlyList<DoctorCheckResult>> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<DoctorCheckResult>();
        var registryPath = PluginDirectoryLayout.GetRegistryFilePath(context.Paths);
        var discoveredBundled = BundledPluginDiscovery.Discover(_bundledPluginsDirectory, context.Host.HostApiVersion);

        PluginRegistryDocument registry;
        if (!File.Exists(registryPath))
        {
            results.Add(new DoctorCheckResult(
                Category,
                "plugins.registry",
                DoctorCheckStatus.Pass,
                "No plugins registered yet.",
                Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = registryPath }));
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
                    "plugins.registry",
                    DoctorCheckStatus.Fail,
                    $"Plugin registry '{registryPath}' is unreadable or corrupted: {ex.Message}",
                    Remediation: $"Repair or remove '{registryPath}' and reinstall plugins.",
                    Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = registryPath }));
                AppendBundledChecks(results, discoveredBundled, userIds: new HashSet<string>(StringComparer.OrdinalIgnoreCase), context, cancellationToken, out _);
                return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
            }

            if (registry.Plugins.Count == 0 && discoveredBundled.Plugins.Count == 0 && discoveredBundled.DuplicateWarnings.Count == 0)
            {
                results.Add(new DoctorCheckResult(
                    Category,
                    "plugins.registry",
                    DoctorCheckStatus.Pass,
                    $"Plugin registry '{registryPath}' is valid (0 plugins registered).",
                    Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = registryPath }));
                return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
            }
        }

        var userIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var degradedIds = new List<string>();
        foreach (var entry in registry.Plugins.OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            userIds.Add(entry.Id);
            var result = CheckPluginEntry(entry, context);
            if (entry.Status == PluginStatus.Degraded)
            {
                degradedIds.Add(entry.Id);
            }

            results.Add(result);
        }

        AppendBundledChecks(results, discoveredBundled, userIds, context, cancellationToken, out var bundledDegradedIds);
        degradedIds.AddRange(bundledDegradedIds);

        if (degradedIds.Count > 0)
        {
            results.Add(new DoctorCheckResult(
                Category,
                "plugins.degraded-summary",
                DoctorCheckStatus.Fail,
                $"{degradedIds.Count} plugin(s) are in degraded state: {string.Join(", ", degradedIds)}.",
                Remediation: $"Reinstall affected plugin(s) with '{context.Host.CommandName} plugin install <id>' or remove them with '{context.Host.CommandName} --no-plugin plugin uninstall <id>'.",
                Details: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["degradedPlugins"] = string.Join(",", degradedIds),
                }));
        }

        return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
    }

    private void AppendBundledChecks(
        List<DoctorCheckResult> results,
        BundledPluginDiscoveryResult discovered,
        HashSet<string> userIds,
        DoctorContext context,
        CancellationToken cancellationToken,
        out List<string> degradedIds)
    {
        degradedIds = [];

        foreach (var warning in discovered.DuplicateWarnings)
        {
            results.Add(new DoctorCheckResult(
                Category,
                "plugins.bundled.duplicate",
                DoctorCheckStatus.Warn,
                warning,
                Remediation: "Remove duplicate plugin directories under the bundled-plugins directory so each plugin id appears once."));
        }

        foreach (var bundled in discovered.Plugins.OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (userIds.Contains(bundled.Id))
            {
                continue;
            }

            results.Add(CheckPluginEntry(bundled, context));
            if (bundled.Status == PluginStatus.Degraded)
            {
                degradedIds.Add(bundled.Id);
            }
        }
    }

    private DoctorCheckResult CheckPluginEntry(PluginRegistryEntry entry, DoctorContext context)
    {
        var checkName = $"plugin.{entry.Id}";
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = entry.Id,
            ["version"] = entry.Version,
            ["installKind"] = entry.InstallKind.ToString().ToLowerInvariant(),
            ["status"] = entry.Status.ToString().ToLowerInvariant(),
            ["enabled"] = entry.Enabled ? "true" : "false",
            ["installPath"] = entry.InstallPath,
        };

        var issues = new List<string>();
        if (entry.Status == PluginStatus.Degraded)
        {
            var reason = string.IsNullOrWhiteSpace(entry.DegradedReason) ? "unknown error" : entry.DegradedReason;
            details["degradedReason"] = reason;
            issues.Add($"marked as degraded ({reason})");
        }

        if (string.IsNullOrWhiteSpace(entry.InstallPath) || !Directory.Exists(entry.InstallPath))
        {
            issues.Add($"install directory '{entry.InstallPath}' does not exist");
            return BuildFailResult(checkName, entry, context, issues, details);
        }

        var manifestPath = Path.Combine(entry.InstallPath, PluginManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            issues.Add($"missing '{PluginManifest.FileName}'");
            return BuildFailResult(checkName, entry, context, issues, details);
        }

        PluginManifest manifest;
        try
        {
            manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
        }
        catch (Exception ex) when (ex is ManifestException or IOException)
        {
            issues.Add($"invalid manifest ({ex.Message})");
            return BuildFailResult(checkName, entry, context, issues, details);
        }

        var validation = ManifestValidator.Validate(
            manifest,
            hostApiVersion: context.Host.HostApiVersion,
            expectedPackageId: entry.Id,
            expectedPackageVersion: entry.Version);

        if (!validation.IsValid)
        {
            issues.Add($"manifest validation failed ({string.Join("; ", validation.Errors)})");
        }

        var tfmSelection = TargetFrameworkSelector.Select(manifest, context.HostTargetFramework);
        if (!tfmSelection.IsSuccess)
        {
            issues.Add(tfmSelection.ErrorMessage ?? $"incompatible with host target framework '{context.HostTargetFramework}'");
        }

        Func<string, bool> integrityFilter = entry.InstallKind == PluginInstallKind.Linked
            ? static relative => !(relative.IndexOf('/') < 0 && SharedContractWhitelist.IsShared(relative))
            : static relative => relative.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase);

        if (!PayloadChecksumCalculator.VerifyDirectoryIntegrity(
                entry.InstallPath,
                manifest,
                out var integrityError,
                integrityFilter))
        {
            issues.Add($"SHA-256 payload integrity failed ({integrityError})");
        }

        if (issues.Count > 0)
        {
            return BuildFailResult(checkName, entry, context, issues, details);
        }

        var stateMsg = entry.Enabled
            ? $"Plugin '{entry.Id}' ({entry.Version}, {entry.InstallKind}) is healthy and passed SHA-256 integrity checks."
            : $"Plugin '{entry.Id}' ({entry.Version}, disabled) files and SHA-256 integrity are intact.";

        return new DoctorCheckResult(Category, checkName, DoctorCheckStatus.Pass, stateMsg, Details: details);
    }

    private DoctorCheckResult BuildFailResult(
        string checkName,
        PluginRegistryEntry entry,
        DoctorContext context,
        List<string> issues,
        Dictionary<string, string> details)
    {
        var remediation = entry.InstallKind switch
        {
            PluginInstallKind.Linked => $"Rebuild the linked plugin directory or run '{context.Host.CommandName} --no-plugin plugin unlink {entry.Id}'.",
            PluginInstallKind.Bundled => $"Reinstall the {context.Host.ApplicationName} bundle or install a user override via '{context.Host.CommandName} plugin install {entry.Id}'.",
            _ => $"Reinstall via '{context.Host.CommandName} plugin install {entry.Id}' or remove via '{context.Host.CommandName} --no-plugin plugin uninstall {entry.Id}'.",
        };

        return new DoctorCheckResult(
            Category,
            checkName,
            DoctorCheckStatus.Fail,
            $"Plugin '{entry.Id}' ({entry.Version}) failed health checks: {string.Join("; ", issues)}.",
            Remediation: remediation,
            Details: details);
    }
}
