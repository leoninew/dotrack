using Dotrack.Abstractions.Host;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;
using Microsoft.Extensions.Configuration;
using NuGet.Versioning;

namespace Dotrack.Plugins.NuGet;

/// <summary>
/// High-level plugin installation and upgrade orchestrator bridging <see cref="NuGetPluginClient"/>
/// with <see cref="LocalPluginManager"/>'s transactional staging, SHA-256 verification, and rollback pipeline.
/// </summary>
public sealed class RemotePluginManager
{
    private readonly LocalPluginManager _localManager;
    private readonly NuGetPluginClient _nuGetClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="RemotePluginManager"/> class.
    /// </summary>
    public RemotePluginManager(
        LocalPluginManager? localManager = null,
        NuGetPluginClient? nuGetClient = null)
    {
        _localManager = localManager ?? new LocalPluginManager();
        _nuGetClient = nuGetClient ?? new NuGetPluginClient();
    }

    /// <summary>
    /// Determines whether <paramref name="packageOrId"/> should be treated as a local <c>.nupkg</c> path
    /// rather than a NuGet package identifier.
    /// </summary>
    public static bool IsLocalPackagePath(string packageOrId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageOrId);
        var trimmed = packageOrId.Trim();
        return trimmed.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase) || File.Exists(trimmed);
    }

    /// <summary>
    /// Installs a plugin from either a local <c>.nupkg</c> path or a configured NuGet source by Package ID.
    /// Always cleans up temporary downloads in <c>finally</c> and rolls back atomically on any failure.
    /// </summary>
    public async Task<PluginInstallResult> InstallAsync(
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        TextWriter standardError,
        string packageOrId,
        NuGetPluginQueryOptions? options = null,
        bool force = false,
        Func<string, string?>? getEnvironmentVariable = null,
        HttpMessageHandler? innerHttpMessageHandler = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(standardError);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageOrId);

        if (IsLocalPackagePath(packageOrId))
        {
            return _localManager.InstallFromPackage(paths, host, packageOrId, force);
        }

        var resolved = await _nuGetClient
            .ResolvePackageAsync(
                packageOrId,
                paths,
                host,
                configuration,
                standardError,
                options,
                getEnvironmentVariable,
                innerHttpMessageHandler,
                cancellationToken)
            .ConfigureAwait(false);

        var downloaded = await _nuGetClient
            .DownloadPackageAsync(resolved, paths, host, options, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return _localManager.InstallFromPackage(
                paths,
                host,
                downloaded.DownloadedNupkgPath,
                force,
                sourceLabel: downloaded.SourceName);
        }
        finally
        {
            TryDeleteDownloadedFile(downloaded.DownloadedNupkgPath);
        }
    }

    /// <summary>
    /// Upgrades a single installed plugin or all installed (non-linked) plugins from configured NuGet sources.
    /// Any download, SHA-256, API compatibility, or conflict failure leaves the previously installed version intact.
    /// </summary>
    public async Task<PluginUpgradeBatchResult> UpgradeAsync(
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        TextWriter standardError,
        string? pluginId,
        bool upgradeAll,
        NuGetPluginQueryOptions? options = null,
        bool force = false,
        Func<string, string?>? getEnvironmentVariable = null,
        HttpMessageHandler? innerHttpMessageHandler = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(standardError);

        var installed = _localManager.List(paths);
        if (!upgradeAll)
        {
            var trimmedId = pluginId?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedId))
            {
                throw new PluginOperationException("Specify a plugin ID to upgrade or pass '--all'.", pluginId: null);
            }

            var target = installed.FirstOrDefault(p =>
                string.Equals(p.Id, trimmedId, StringComparison.OrdinalIgnoreCase))
                ?? throw new PluginOperationException($"Plugin '{trimmedId}' is not installed.", trimmedId);

            if (target.InstallKind == PluginInstallKind.Linked)
            {
                throw new PluginOperationException(
                    $"Plugin '{target.Id}' is linked from local directory '{target.InstallPath}' and cannot be upgraded via NuGet.",
                    target.Id);
            }

            var item = await UpgradeEntryAsync(
                target,
                paths,
                host,
                configuration,
                standardError,
                options,
                force,
                getEnvironmentVariable,
                innerHttpMessageHandler,
                cancellationToken).ConfigureAwait(false);

            return new PluginUpgradeBatchResult([item]);
        }

        var results = new List<PluginUpgradeItemResult>(installed.Count);
        foreach (var entry in installed)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (entry.InstallKind == PluginInstallKind.Linked)
            {
                results.Add(new PluginUpgradeItemResult(
                    entry.Id,
                    PluginUpgradeStatus.SkippedLinked,
                    entry.Version,
                    entry.Version,
                    entry.Source,
                    ErrorMessage: null,
                    Warnings: []));
                continue;
            }

            var item = await UpgradeEntryAsync(
                entry,
                paths,
                host,
                configuration,
                standardError,
                options,
                force,
                getEnvironmentVariable,
                innerHttpMessageHandler,
                cancellationToken).ConfigureAwait(false);
            results.Add(item);
        }

        return new PluginUpgradeBatchResult(results);
    }

    private async Task<PluginUpgradeItemResult> UpgradeEntryAsync(
        PluginRegistryEntry entry,
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        TextWriter standardError,
        NuGetPluginQueryOptions? options,
        bool force,
        Func<string, string?>? getEnvironmentVariable,
        HttpMessageHandler? innerHttpMessageHandler,
        CancellationToken cancellationToken)
    {
        var opts = options ?? new NuGetPluginQueryOptions();

        try
        {
            var resolved = await _nuGetClient
                .ResolvePackageAsync(
                    entry.Id,
                    paths,
                    host,
                    configuration,
                    standardError,
                    opts,
                    getEnvironmentVariable,
                    innerHttpMessageHandler,
                    cancellationToken)
                .ConfigureAwait(false);

            if (NuGetVersion.TryParse(entry.Version, out var installedVersion))
            {
                var comparison = VersionComparer.Default.Compare(resolved.Version, installedVersion);
                var isUpToDate = string.IsNullOrWhiteSpace(opts.Version)
                    ? comparison <= 0
                    : comparison == 0;

                if (isUpToDate)
                {
                    return new PluginUpgradeItemResult(
                        entry.Id,
                        PluginUpgradeStatus.UpToDate,
                        entry.Version,
                        resolved.Version.ToNormalizedString(),
                        resolved.Source.Name,
                        ErrorMessage: null,
                        Warnings: []);
                }
            }

            var downloaded = await _nuGetClient
                .DownloadPackageAsync(resolved, paths, host, opts, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                var installResult = _localManager.InstallFromPackage(
                    paths,
                    host,
                    downloaded.DownloadedNupkgPath,
                    force,
                    sourceLabel: downloaded.SourceName);

                return new PluginUpgradeItemResult(
                    entry.Id,
                    PluginUpgradeStatus.Upgraded,
                    entry.Version,
                    installResult.Entry.Version,
                    downloaded.SourceName,
                    ErrorMessage: null,
                    installResult.Warnings,
                    installResult);
            }
            finally
            {
                TryDeleteDownloadedFile(downloaded.DownloadedNupkgPath);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PluginOperationException ex)
        {
            return new PluginUpgradeItemResult(
                entry.Id,
                PluginUpgradeStatus.Failed,
                entry.Version,
                NewVersion: null,
                SourceName: null,
                ErrorMessage: ex.Message,
                Warnings: []);
        }
    }

    private static void TryDeleteDownloadedFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of downloaded temporary archive.
        }
    }
}
