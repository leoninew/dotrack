using Dotrack.Abstractions.Host;
using Dotrack.Plugins.Manifest;
using NuGet.Versioning;

namespace Dotrack.Plugins.Registry;

/// <summary>
/// Result returned by <see cref="BundledPluginDiscovery.Discover"/>.
/// </summary>
/// <param name="Plugins">Deduplicated read-only bundled plugin entries ordered by plugin identifier.</param>
/// <param name="DuplicateWarnings">Diagnostic warnings produced when multiple directories declared the same plugin identifier.</param>
public sealed record BundledPluginDiscoveryResult(
    IReadOnlyList<PluginRegistryEntry> Plugins,
    IReadOnlyList<string> DuplicateWarnings)
{
    /// <summary>Shared empty discovery result.</summary>
    public static BundledPluginDiscoveryResult Empty { get; } = new([], []);
}

/// <summary>
/// Read-only scanner for bundled plugins shipped alongside the host executable under
/// <c>&lt;BundledPluginsDirectory&gt;/&lt;dir&gt;/dotrack-plugin.json</c> (flat single-level layout).
/// Never writes to <c>&lt;DataDir&gt;/plugins.json</c>.
/// </summary>
public static class BundledPluginDiscovery
{
    /// <summary>Canonical <see cref="PluginRegistryEntry.Source"/> marker for bundled plugins.</summary>
    public const string BundledSourceLabel = "bundled";

    /// <summary>
    /// Scans immediate subdirectories of <paramref name="bundledPluginsDirectory"/> for <c>dotrack-plugin.json</c>
    /// manifests, validates basic manifest metadata (and optional <paramref name="hostApiVersion"/> compatibility),
    /// resolves duplicate plugin identifiers by highest SemVer, and records corrupt manifests as <see cref="PluginStatus.Degraded"/>.
    /// </summary>
    public static BundledPluginDiscoveryResult Discover(
        string? bundledPluginsDirectory,
        HostApiVersion? hostApiVersion = null)
    {
        if (string.IsNullOrWhiteSpace(bundledPluginsDirectory))
        {
            return BundledPluginDiscoveryResult.Empty;
        }

        var rootDir = bundledPluginsDirectory.Trim();
        if (!Directory.Exists(rootDir))
        {
            return BundledPluginDiscoveryResult.Empty;
        }

        IEnumerable<string> subDirectories;
        try
        {
            subDirectories = Directory.EnumerateDirectories(rootDir)
                .OrderBy(static d => d, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BundledPluginDiscoveryResult(
                [],
                [$"Unable to enumerate bundled plugins directory '{rootDir}': {ex.Message}"]);
        }

        var candidates = new List<PluginRegistryEntry>();
        foreach (var subDir in subDirectories)
        {
            var manifestPath = Path.Combine(subDir, PluginManifest.FileName);
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            candidates.Add(ReadBundledEntry(subDir, manifestPath, hostApiVersion));
        }

        if (candidates.Count == 0)
        {
            return BundledPluginDiscoveryResult.Empty;
        }

        var resolvedPlugins = new List<PluginRegistryEntry>();
        var duplicateWarnings = new List<string>();

        foreach (var group in candidates.GroupBy(static c => c.Id, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group
                .OrderByDescending(static e => e.Status == PluginStatus.Healthy ? 1 : 0)
                .ThenByDescending(static e => NuGetVersion.TryParse(e.Version, out _) ? 1 : 0)
                .ThenByDescending(static e => e.Version, SemVerStringComparer.Instance)
                .ThenBy(static e => e.InstallPath, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var winner = ordered[0];
            resolvedPlugins.Add(winner);

            if (ordered.Length > 1)
            {
                var ignored = string.Join(
                    ", ",
                    ordered.Skip(1).Select(static e => $"{e.Version} ({e.InstallPath})"));
                duplicateWarnings.Add(
                    $"Duplicate bundled plugin id '{winner.Id}' found under '{rootDir}'. Selected highest version '{winner.Version}' ({winner.InstallPath}); ignored: {ignored}.");
            }
        }

        resolvedPlugins.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Id, b.Id));
        return new BundledPluginDiscoveryResult(resolvedPlugins, duplicateWarnings);
    }

    private static PluginRegistryEntry ReadBundledEntry(
        string subDir,
        string manifestPath,
        HostApiVersion? hostApiVersion)
    {
        var fullDir = Path.GetFullPath(subDir);
        var fallbackId = Path.GetFileName(fullDir);
        var timestamp = GetManifestTimestampUtc(manifestPath);

        PluginManifest manifest;
        try
        {
            manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
        }
        catch (Exception ex) when (ex is ManifestException or IOException or UnauthorizedAccessException)
        {
            return new PluginRegistryEntry
            {
                Id = fallbackId,
                Version = "0.0.0",
                InstallKind = PluginInstallKind.Bundled,
                InstallPath = fullDir,
                Enabled = false,
                Status = PluginStatus.Degraded,
                DegradedReason = $"invalid-manifest: {ex.Message}",
                InstalledAtUtc = timestamp,
                Source = BundledSourceLabel,
                Commands = [],
            };
        }

        var id = string.IsNullOrWhiteSpace(manifest.Id) ? fallbackId : manifest.Id.Trim();
        var version = string.IsNullOrWhiteSpace(manifest.Version) ? "0.0.0" : manifest.Version.Trim();
        var commands = manifest.Commands is { Count: > 0 }
            ? manifest.Commands.ToList()
            : [];

        var validation = ManifestValidator.Validate(
            manifest,
            hostApiVersion: hostApiVersion);

        if (!validation.IsValid)
        {
            var prefix = validation.IsIncompatibleApi ? "incompatible-api: " : "invalid-manifest: ";
            return new PluginRegistryEntry
            {
                Id = id,
                Version = version,
                InstallKind = PluginInstallKind.Bundled,
                InstallPath = fullDir,
                Enabled = false,
                Status = PluginStatus.Degraded,
                DegradedReason = prefix + string.Join("; ", validation.Errors),
                InstalledAtUtc = timestamp,
                Source = BundledSourceLabel,
                Commands = commands,
            };
        }

        return new PluginRegistryEntry
        {
            Id = id,
            Version = version,
            InstallKind = PluginInstallKind.Bundled,
            InstallPath = fullDir,
            Enabled = true,
            Status = PluginStatus.Healthy,
            DegradedReason = null,
            InstalledAtUtc = timestamp,
            Source = BundledSourceLabel,
            Commands = commands,
        };
    }

    private static DateTimeOffset GetManifestTimestampUtc(string manifestPath)
    {
        try
        {
            return new DateTimeOffset(File.GetLastWriteTimeUtc(manifestPath), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTimeOffset.MinValue;
        }
    }

    private sealed class SemVerStringComparer : IComparer<string>
    {
        public static SemVerStringComparer Instance { get; } = new();

        public int Compare(string? x, string? y)
        {
            var xOk = NuGetVersion.TryParse(x, out var vx);
            var yOk = NuGetVersion.TryParse(y, out var vy);

            if (xOk && yOk)
            {
                return VersionComparer.Default.Compare(vx, vy);
            }

            if (xOk != yOk)
            {
                return xOk ? 1 : -1;
            }

            return StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }
    }
}
