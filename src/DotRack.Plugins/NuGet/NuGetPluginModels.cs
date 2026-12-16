using DotRack.Plugins.Installation;
using DotRack.Plugins.Sources;
using NuGet.Versioning;

namespace DotRack.Plugins.NuGet;

/// <summary>
/// Options controlling NuGet plugin version resolution, caching, source selection, and authentication.
/// </summary>
public sealed class NuGetPluginQueryOptions
{
    /// <summary>Gets or sets an optional source name, feed URL, or local directory path (<c>--source</c>).</summary>
    public string? Source { get; init; }

    /// <summary>Gets or sets an exact semantic version string (<c>--version</c>).</summary>
    public string? Version { get; init; }

    /// <summary>Gets or sets a value indicating whether prerelease SemVer2 versions are included (<c>--prerelease</c>).</summary>
    public bool IncludePrerelease { get; init; }

    /// <summary>Gets or sets a value indicating whether HTTP/local NuGet caches are bypassed (<c>--no-cache</c>).</summary>
    public bool NoCache { get; init; }

    /// <summary>Gets or sets an optional opt-in <c>nuget.config</c> file path (<c>--nuget-config</c>).</summary>
    public string? NuGetConfigPath { get; init; }

    /// <summary>Gets or sets an explicit secret read from <c>--password-stdin</c> or <c>--password-env</c>.</summary>
    public string? ExplicitSecret { get; init; }

    /// <summary>Gets or sets a non-secret label describing <see cref="ExplicitSecret"/>.</summary>
    public string? ExplicitSecretProvenance { get; init; }

    /// <summary>Gets or sets a value indicating whether interactive credential prompts are enabled (<c>--interactive</c>).</summary>
    public bool Interactive { get; init; }
}

/// <summary>
/// Resolved remote or local-feed NuGet package metadata paired with its authenticated source repository.
/// </summary>
public sealed record ResolvedNuGetPluginPackage(
    string PackageId,
    NuGetVersion Version,
    PluginSourceEntry Source,
    AuthenticatedSourceRepository AuthenticatedRepository);

/// <summary>
/// Downloaded temporary <c>.nupkg</c> package stored under <c>&lt;CacheDir&gt;/downloads/</c>.
/// </summary>
public sealed record DownloadedNuGetPluginPackage(
    string PackageId,
    NuGetVersion Version,
    string SourceName,
    string SourceUrl,
    string DownloadedNupkgPath);

/// <summary>
/// Outcome status for an individual plugin upgrade operation.
/// </summary>
public enum PluginUpgradeStatus
{
    /// <summary>The plugin was upgraded to a newer (or explicitly requested) version.</summary>
    Upgraded,

    /// <summary>The installed plugin is already at the latest matching version.</summary>
    UpToDate,

    /// <summary>The plugin is locally linked via <c>plugin link</c> and skipped during <c>--all</c>.</summary>
    SkippedLinked,

    /// <summary>The upgrade attempt failed; any prior installed version remains intact.</summary>
    Failed,
}

/// <summary>
/// Per-plugin upgrade outcome returned by <see cref="RemotePluginManager.UpgradeAsync"/>.
/// </summary>
public sealed record PluginUpgradeItemResult(
    string PluginId,
    PluginUpgradeStatus Status,
    string? PreviousVersion,
    string? NewVersion,
    string? SourceName,
    string? ErrorMessage,
    IReadOnlyList<string> Warnings,
    PluginInstallResult? InstallResult = null);

/// <summary>
/// Aggregated outcome of a single-plugin or <c>--all</c> upgrade invocation.
/// </summary>
public sealed record PluginUpgradeBatchResult(
    IReadOnlyList<PluginUpgradeItemResult> Items)
{
    /// <summary>Gets a value indicating whether any item failed to upgrade.</summary>
    public bool HasFailures => Items.Any(static i => i.Status == PluginUpgradeStatus.Failed);
}
