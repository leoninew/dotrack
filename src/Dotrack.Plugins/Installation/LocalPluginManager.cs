using Dotrack.Abstractions.Host;
using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;
using NuGet.Packaging;

namespace Dotrack.Plugins.Installation;

/// <summary>
/// Manages offline <c>.nupkg</c> atomic transactional installation/rollback, local directory linking/unlinking,
/// enable/disable toggling, inspection, and safe uninstallation (including degraded plugins).
/// </summary>
public sealed class LocalPluginManager
{
    /// <summary>Expected NuGet package type declared by all Dotrack plugin packages.</summary>
    public const string DotrackPluginPackageType = "DotrackPlugin";

    private readonly PluginRegistryStore _registryStore;
    private readonly string _hostTargetFramework;
    private readonly string? _bundledPluginsDirectory;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalPluginManager"/> class.
    /// </summary>
    public LocalPluginManager(
        PluginRegistryStore? registryStore = null,
        string? hostTargetFramework = null,
        string? bundledPluginsDirectory = null)
    {
        _registryStore = registryStore ?? new PluginRegistryStore();
        _hostTargetFramework = string.IsNullOrWhiteSpace(hostTargetFramework)
            ? TargetFrameworkSelector.CurrentHostTargetFramework
            : hostTargetFramework.Trim();
        _bundledPluginsDirectory = string.IsNullOrWhiteSpace(bundledPluginsDirectory)
            ? null
            : bundledPluginsDirectory.Trim();
    }

    /// <summary>
    /// Installs a plugin from a local <c>.nupkg</c> archive using a transactional staging-and-rollback pipeline.
    /// </summary>
    public PluginInstallResult InstallFromPackage(
        IHostPaths paths,
        IHostMetadata host,
        string nupkgPath,
        bool force = false,
        string? sourceLabel = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(nupkgPath);

        var fullNupkgPath = Path.GetFullPath(nupkgPath.Trim());
        if (!File.Exists(fullNupkgPath))
        {
            throw new PluginOperationException(
                $"Plugin package file '{nupkgPath}' was not found. Provide a valid local '.nupkg' file path.",
                pluginId: null);
        }

        if (!fullNupkgPath.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginOperationException(
                $"File '{nupkgPath}' does not have a '.nupkg' extension.",
                pluginId: null);
        }

        var warnings = new List<string>();
        string packageId;
        string packageVersion;
        string stagingDir = string.Empty;
        string? backupDir = null;
        string? targetVersionDir = null;
        var activatedTargetDir = false;

        try
        {
            // 1. Inspect .nuspec metadata and extract payload into isolated staging directory.
            using (var archiveReader = new PackageArchiveReader(fullNupkgPath))
            {
                var nuspec = archiveReader.NuspecReader;
                packageId = PluginDirectoryLayout.ValidatePathSegment(nuspec.GetId(), "packageId");
                packageVersion = PluginDirectoryLayout.ValidatePathSegment(
                    nuspec.GetVersion().ToNormalizedString(),
                    "packageVersion");

                var packageTypes = nuspec.GetPackageTypes();
                var isDotrackPlugin = packageTypes.Any(static pt =>
                    string.Equals(pt.Name, DotrackPluginPackageType, StringComparison.OrdinalIgnoreCase));

                if (!isDotrackPlugin)
                {
                    throw new PluginOperationException(
                        $"Package '{packageId} {packageVersion}' does not declare PackageType '{DotrackPluginPackageType}'.",
                        packageId);
                }

                stagingDir = Path.Combine(
                    paths.CacheDirectory,
                    "staging",
                    $"{packageId}-{Guid.NewGuid():N}");
                Directory.CreateDirectory(stagingDir);

                ExtractPluginPayloadSafely(archiveReader, stagingDir, packageId);
            }

            // 2. Load & validate dotrack-plugin.json inside staging directory.
            var stagedManifestPath = Path.Combine(stagingDir, PluginManifest.FileName);
            if (!File.Exists(stagedManifestPath))
            {
                throw new PluginOperationException(
                    $"Package '{packageId} {packageVersion}' is missing required '{PluginManifest.FileName}' at package root.",
                    packageId);
            }

            PluginManifest manifest;
            try
            {
                manifest = PluginManifestSerializer.LoadFromFile(stagedManifestPath);
            }
            catch (ManifestException ex)
            {
                throw new PluginOperationException(
                    $"Package '{packageId} {packageVersion}' has an invalid manifest: {ex.Message}",
                    packageId,
                    ex);
            }

            ValidateManifestAndApiCompatibility(
                manifest,
                host.HostApiVersion,
                packageId,
                packageVersion,
                force,
                warnings);

            // 3. Verify SHA-256 payload integrity (strictly over dotrack/** matching AssembleDotrackPackageTask).
            if (!PayloadChecksumCalculator.VerifyDirectoryIntegrity(
                    stagingDir,
                    manifest,
                    out var integrityError,
                    static relative => relative.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase)))
            {
                throw new PluginOperationException(
                    $"Package '{packageId} {packageVersion}' failed SHA-256 integrity verification: {integrityError}",
                    packageId);
            }

            // 4. Verify target framework compatibility with current host runtime.
            var tfmSelection = TargetFrameworkSelector.Select(manifest, _hostTargetFramework);
            if (!tfmSelection.IsSuccess)
            {
                throw new PluginOperationException(
                    tfmSelection.ErrorMessage ?? $"Plugin '{packageId}' is not compatible with host '{_hostTargetFramework}'.",
                    packageId);
            }

            // 5. Check top-level command conflicts against reserved host commands and other enabled plugins (including bundled).
            // Installing the SAME id as a bundled plugin is allowed so user packages smoothly override bundled ones.
            var existingRegistry = _registryStore.LoadRegistry(paths);
            var effectiveRegistry = _registryStore.LoadEffectiveRegistry(paths, _bundledPluginsDirectory, host.HostApiVersion);
            try
            {
                PluginRegistryStore.ValidateTopLevelCommandConflicts(effectiveRegistry, manifest.Id, manifest.Commands);
            }
            catch (PluginCommandConflictException ex)
            {
                throw new PluginOperationException(ex.Message, manifest.Id, ex);
            }

            var existingEntry = existingRegistry.Plugins.FirstOrDefault(p =>
                string.Equals(p.Id, manifest.Id, StringComparison.OrdinalIgnoreCase));
            var wasUpgrade = existingEntry is not null;
            var previousVersion = existingEntry?.Version;
            var previousInstalledDir = existingEntry is { InstallKind: PluginInstallKind.Installed }
                ? existingEntry.InstallPath
                : null;

            // 6. Transactional directory swap & atomic registry/index update.
            targetVersionDir = PluginDirectoryLayout.GetPluginVersionDirectory(paths, manifest.Id, manifest.Version);
            var pluginRootDir = Path.GetDirectoryName(targetVersionDir)!;
            Directory.CreateDirectory(pluginRootDir);

            if (Directory.Exists(targetVersionDir))
            {
                backupDir = Path.Combine(
                    paths.CacheDirectory,
                    "staging",
                    $"{packageId}-backup-{Guid.NewGuid():N}");
                MoveDirectoryAcrossVolumesSafe(targetVersionDir, backupDir);
            }

            MoveDirectoryAcrossVolumesSafe(stagingDir, targetVersionDir);
            activatedTargetDir = true;

            var newEntry = new PluginRegistryEntry
            {
                Id = manifest.Id,
                Version = manifest.Version,
                InstallKind = PluginInstallKind.Installed,
                InstallPath = targetVersionDir,
                Enabled = true,
                Status = PluginStatus.Healthy,
                DegradedReason = null,
                InstalledAtUtc = DateTimeOffset.UtcNow,
                Source = string.IsNullOrWhiteSpace(sourceLabel) ? fullNupkgPath : sourceLabel.Trim(),
                Commands = [.. manifest.Commands],
            };

            _registryStore.RegisterOrUpdatePlugin(paths, newEntry);

            // Best-effort cleanup of backup and superseded version directory after registry commit succeeds.
            if (backupDir is not null)
            {
                TryDeleteDirectoryWithRetries(backupDir);
                backupDir = null;
            }

            if (!string.IsNullOrWhiteSpace(previousInstalledDir) &&
                !string.Equals(
                    Path.GetFullPath(previousInstalledDir),
                    Path.GetFullPath(targetVersionDir),
                    StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteDirectoryWithRetries(previousInstalledDir);
            }

            return new PluginInstallResult(newEntry, manifest, warnings, wasUpgrade, previousVersion);
        }
        catch (Exception ex) when (ex is not PluginOperationException)
        {
            RollbackFailedInstall(activatedTargetDir, targetVersionDir, backupDir);
            throw new PluginOperationException($"Failed to install plugin package '{nupkgPath}': {ex.Message}", null, ex);
        }
        catch (PluginOperationException)
        {
            RollbackFailedInstall(activatedTargetDir, targetVersionDir, backupDir);
            throw;
        }
        finally
        {
            if (!string.IsNullOrEmpty(stagingDir) && Directory.Exists(stagingDir))
            {
                TryDeleteDirectoryWithRetries(stagingDir);
            }
        }
    }

    /// <summary>
    /// Links a local plugin build output directory (containing local <c>dotrack-plugin.json</c>) for development debugging.
    /// </summary>
    public PluginInstallResult LinkDirectory(
        IHostPaths paths,
        IHostMetadata host,
        string directoryPath,
        bool force = false)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        var fullDir = Path.GetFullPath(directoryPath.Trim());
        if (!Directory.Exists(fullDir))
        {
            throw new PluginOperationException($"Plugin directory '{directoryPath}' does not exist.", pluginId: null);
        }

        var manifestPath = Path.Combine(fullDir, PluginManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            throw new PluginOperationException(
                $"Directory '{fullDir}' does not contain '{PluginManifest.FileName}'. Build the plugin project with Dotrack.Sdk first.",
                pluginId: null);
        }

        PluginManifest manifest;
        try
        {
            manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
        }
        catch (ManifestException ex)
        {
            throw new PluginOperationException($"Invalid manifest in '{fullDir}': {ex.Message}", null, ex);
        }

        var warnings = new List<string>();
        ValidateManifestAndApiCompatibility(
            manifest,
            host.HostApiVersion,
            expectedId: null,
            expectedVersion: null,
            force,
            warnings);

        if (!PayloadChecksumCalculator.VerifyDirectoryIntegrity(
                fullDir,
                manifest,
                out var integrityError,
                static relative => !(relative.IndexOf('/') < 0 && SharedContractWhitelist.IsShared(relative))))
        {
            throw new PluginOperationException(
                $"Local plugin directory '{fullDir}' failed integrity verification: {integrityError}",
                manifest.Id);
        }

        var tfmSelection = TargetFrameworkSelector.Select(manifest, _hostTargetFramework);
        if (!tfmSelection.IsSuccess)
        {
            throw new PluginOperationException(
                tfmSelection.ErrorMessage ?? $"Linked plugin '{manifest.Id}' is not compatible with host '{_hostTargetFramework}'.",
                manifest.Id);
        }

        var existingRegistry = _registryStore.LoadRegistry(paths);
        var effectiveRegistry = _registryStore.LoadEffectiveRegistry(paths, _bundledPluginsDirectory, host.HostApiVersion);
        try
        {
            PluginRegistryStore.ValidateTopLevelCommandConflicts(effectiveRegistry, manifest.Id, manifest.Commands);
        }
        catch (PluginCommandConflictException ex)
        {
            throw new PluginOperationException(ex.Message, manifest.Id, ex);
        }

        var existingEntry = existingRegistry.Plugins.FirstOrDefault(p =>
            string.Equals(p.Id, manifest.Id, StringComparison.OrdinalIgnoreCase));

        var entry = new PluginRegistryEntry
        {
            Id = manifest.Id,
            Version = manifest.Version,
            InstallKind = PluginInstallKind.Linked,
            InstallPath = fullDir,
            Enabled = true,
            Status = PluginStatus.Healthy,
            DegradedReason = null,
            InstalledAtUtc = DateTimeOffset.UtcNow,
            Source = $"link:{fullDir}",
            Commands = [.. manifest.Commands],
        };

        _registryStore.RegisterOrUpdatePlugin(paths, entry);
        return new PluginInstallResult(entry, manifest, warnings, existingEntry is not null, existingEntry?.Version);
    }

    /// <summary>
    /// Unlinks a previously linked local development plugin without deleting the developer's build directory.
    /// </summary>
    public PluginRegistryEntry Unlink(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var registry = _registryStore.LoadRegistry(paths);
        var entry = FindUserEntryOrRejectBundled(registry, pluginId, "unlinked");

        if (entry.InstallKind != PluginInstallKind.Linked)
        {
            throw new PluginOperationException(
                $"Plugin '{entry.Id}' is an installed package, not a linked directory. Use 'plugin uninstall {entry.Id}' instead.",
                entry.Id);
        }

        _registryStore.RemovePlugin(paths, entry.Id);
        return entry;
    }

    /// <summary>
    /// Lists all effective plugins (persisted user entries merged with read-only bundled plugins, user winning on same id)
    /// ordered deterministically by identifier.
    /// </summary>
    public IReadOnlyList<PluginRegistryEntry> List(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var registry = _registryStore.LoadEffectiveRegistry(paths, _bundledPluginsDirectory, HostApiVersion.Current);
        return registry.Plugins
            .OrderBy(static p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Retrieves detailed registry and manifest metadata for a single plugin (user override or read-only bundled).
    /// </summary>
    public PluginInfoResult GetInfo(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var registry = _registryStore.LoadEffectiveRegistry(paths, _bundledPluginsDirectory, HostApiVersion.Current);
        var entry = FindEntryOrThrow(registry, pluginId);

        PluginManifest? manifest = null;
        string? loadError = null;
        if (!string.IsNullOrWhiteSpace(entry.InstallPath))
        {
            var manifestPath = Path.Combine(entry.InstallPath, PluginManifest.FileName);
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
                }
                catch (Exception ex) when (ex is ManifestException or IOException)
                {
                    loadError = ex.Message;
                }
            }
            else
            {
                loadError = $"Manifest file '{manifestPath}' was not found.";
            }
        }

        return new PluginInfoResult(entry, manifest, loadError);
    }

    /// <summary>
    /// Enables a disabled or degraded plugin after verifying top-level command uniqueness.
    /// </summary>
    public PluginRegistryEntry Enable(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var userRegistry = _registryStore.LoadRegistry(paths);
        var userEntry = FindUserEntryOrRejectBundled(userRegistry, pluginId, "enabled");

        try
        {
            var effectiveRegistry = _registryStore.LoadEffectiveRegistry(paths, _bundledPluginsDirectory, HostApiVersion.Current);
            PluginRegistryStore.ValidateTopLevelCommandConflicts(effectiveRegistry, userEntry.Id, userEntry.Commands);
            if (!_registryStore.SetEnabled(paths, userEntry.Id, enabled: true))
            {
                throw new PluginOperationException($"Plugin '{pluginId}' is not installed.", pluginId);
            }
        }
        catch (PluginCommandConflictException ex)
        {
            throw new PluginOperationException(ex.Message, pluginId, ex);
        }

        var updated = _registryStore.LoadRegistry(paths);
        return FindEntryOrThrow(updated, userEntry.Id);
    }

    /// <summary>
    /// Disables a registered plugin and removes its routes from <c>command-index.json</c>.
    /// </summary>
    public PluginRegistryEntry Disable(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var userRegistry = _registryStore.LoadRegistry(paths);
        var userEntry = FindUserEntryOrRejectBundled(userRegistry, pluginId, "disabled");

        if (!_registryStore.SetEnabled(paths, userEntry.Id, enabled: false))
        {
            throw new PluginOperationException($"Plugin '{pluginId}' is not installed.", pluginId);
        }

        var updated = _registryStore.LoadRegistry(paths);
        return FindEntryOrThrow(updated, userEntry.Id);
    }

    /// <summary>
    /// Uninstalls a user-installed or linked plugin (even if <see cref="PluginStatus.Degraded"/> or its directory is missing/corrupted).
    /// Rejects read-only bundled-only plugins with <see cref="PluginRegistryException"/> without deleting bundled files.
    /// Removes registry/index entries first, then deletes versioned storage for installed plugins (never deletes linked directories).
    /// </summary>
    public PluginUninstallResult Uninstall(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);

        var registry = _registryStore.LoadRegistry(paths);
        var entry = FindUserEntryOrRejectBundled(registry, pluginId, "uninstalled");
        var warnings = new List<string>();

        // Always update registry and command index first so broken/locked plugins are cleanly detached.
        _registryStore.RemovePlugin(paths, entry.Id);

        var deletedDirectory = false;
        var cleanedHistoricalDirs = 0;
        if (entry.InstallKind == PluginInstallKind.Installed)
        {
            if (!string.IsNullOrWhiteSpace(entry.InstallPath) &&
                Directory.Exists(entry.InstallPath))
            {
                if (TryDeleteDirectoryWithRetries(entry.InstallPath))
                {
                    deletedDirectory = true;
                }
                else
                {
                    warnings.Add($"Plugin '{entry.Id}' was removed from the registry, but directory '{entry.InstallPath}' could not be deleted because files are in use.");
                }
            }

            // Clean any leftover historical version subdirectories under <PluginsDirectory>/<id>/ and remove the empty parent directory.
            var pluginFamilyDir = TryGetPluginFamilyDirectory(paths, entry.Id);
            if (!string.IsNullOrEmpty(pluginFamilyDir) && Directory.Exists(pluginFamilyDir))
            {
                foreach (var remainingSubDir in Directory.EnumerateDirectories(pluginFamilyDir))
                {
                    if (TryDeleteDirectoryWithRetries(remainingSubDir))
                    {
                        cleanedHistoricalDirs++;
                    }
                    else
                    {
                        warnings.Add($"Leftover historical plugin directory '{remainingSubDir}' could not be deleted because files are in use.");
                    }
                }

                foreach (var remainingFile in Directory.EnumerateFiles(pluginFamilyDir))
                {
                    TryDeleteFileWithRetries(remainingFile);
                }

                if (!Directory.EnumerateFileSystemEntries(pluginFamilyDir).Any())
                {
                    TryDeleteDirectoryWithRetries(pluginFamilyDir);
                }
            }
            else if (!string.IsNullOrWhiteSpace(entry.InstallPath))
            {
                var parentDir = Path.GetDirectoryName(entry.InstallPath);
                if (!string.IsNullOrEmpty(parentDir) &&
                    Directory.Exists(parentDir) &&
                    !Directory.EnumerateFileSystemEntries(parentDir).Any())
                {
                    TryDeleteDirectoryWithRetries(parentDir);
                }
            }
        }

        // Clean orphan download cache artifacts matching <CacheDir>/downloads/<id>.*
        var cleanedCacheFiles = CleanOrphanDownloadCache(paths, entry.Id);

        return new PluginUninstallResult(
            entry,
            deletedDirectory,
            warnings,
            cleanedHistoricalDirs,
            cleanedCacheFiles);
    }

    private static void ValidateManifestAndApiCompatibility(
        PluginManifest manifest,
        HostApiVersion hostApiVersion,
        string? expectedId,
        string? expectedVersion,
        bool force,
        List<string> warnings)
    {
        var validation = ManifestValidator.Validate(
            manifest,
            hostApiVersion: force ? null : hostApiVersion,
            expectedPackageId: expectedId,
            expectedPackageVersion: expectedVersion);

        if (!validation.IsValid)
        {
            throw new PluginOperationException(
                $"Plugin '{manifest.Id}' manifest validation failed: {string.Join("; ", validation.Errors)}",
                manifest.Id);
        }

        if (force &&
            HostApiVersion.TryParse(manifest.HostApiVersion, out var requiredApi) &&
            !hostApiVersion.IsCompatibleWith(requiredApi))
        {
            warnings.Add(
                $"Warning: forcing installation of plugin '{manifest.Id}' targeting hostApiVersion '{requiredApi}' on host API '{hostApiVersion}'.");
        }
    }

    private static void ExtractPluginPayloadSafely(
        PackageArchiveReader archiveReader,
        string stagingDir,
        string packageId)
    {
        var stagingFullPath = Path.GetFullPath(stagingDir);
        var stagingPrefix = stagingFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? stagingFullPath
            : stagingFullPath + Path.DirectorySeparatorChar;

        foreach (var rawEntry in archiveReader.GetFiles())
        {
            var normalized = rawEntry.Replace('\\', '/').TrimStart('/');
            if (!normalized.Equals(PluginManifest.FileName, StringComparison.OrdinalIgnoreCase) &&
                !normalized.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (normalized.Contains("..", StringComparison.Ordinal) ||
                normalized.Contains(':', StringComparison.Ordinal))
            {
                throw new PluginOperationException(
                    $"Package '{packageId}' contains an unsafe archive entry path '{rawEntry}'.",
                    packageId);
            }

            var destinationPath = Path.GetFullPath(
                Path.Combine(stagingFullPath, normalized.Replace('/', Path.DirectorySeparatorChar)));

            if (!destinationPath.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new PluginOperationException(
                    $"Package '{packageId}' entry '{rawEntry}' attempts directory traversal outside staging root.",
                    packageId);
            }

            var parentDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            using var sourceStream = archiveReader.GetStream(rawEntry);
            using var targetStream = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            sourceStream.CopyTo(targetStream);
        }
    }

    private static void RollbackFailedInstall(
        bool activatedTargetDir,
        string? targetVersionDir,
        string? backupDir)
    {
        if (activatedTargetDir && !string.IsNullOrEmpty(targetVersionDir) && Directory.Exists(targetVersionDir))
        {
            TryDeleteDirectoryWithRetries(targetVersionDir);
        }

        if (!string.IsNullOrEmpty(backupDir) &&
            Directory.Exists(backupDir) &&
            !string.IsNullOrEmpty(targetVersionDir))
        {
            try
            {
                MoveDirectoryAcrossVolumesSafe(backupDir, targetVersionDir);
            }
            catch (IOException)
            {
                // Best-effort rollback restoration.
            }
        }
    }

    private static void MoveDirectoryAcrossVolumesSafe(string sourceDir, string destinationDir)
    {
        try
        {
            Directory.Move(sourceDir, destinationDir);
        }
        catch (IOException)
        {
            // Fallback for cross-volume moves (e.g., cache on different drive/mount than data dir).
            CopyDirectoryRecursive(sourceDir, destinationDir);
            TryDeleteDirectoryWithRetries(sourceDir);
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            var destSubDir = Path.Combine(destinationDir, Path.GetFileName(subDir));
            CopyDirectoryRecursive(subDir, destSubDir);
        }
    }

    private static bool TryDeleteDirectoryWithRetries(string path, int maxAttempts = 5)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (!Directory.Exists(path))
            {
                return true;
            }

            try
            {
                Directory.Delete(path, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == maxAttempts)
                {
                    return false;
                }

                Thread.Sleep(50 * attempt);
            }
        }

        return !Directory.Exists(path);
    }

    private static string? TryGetPluginFamilyDirectory(IHostPaths paths, string pluginId)
    {
        try
        {
            var safeId = PluginDirectoryLayout.ValidatePathSegment(pluginId, "pluginId");
            var root = Path.GetFullPath(paths.PluginsDirectory);
            var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
                ? root
                : root + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(Path.Combine(root, safeId));
            return candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                ? candidate
                : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static int CleanOrphanDownloadCache(IHostPaths paths, string pluginId)
    {
        var downloadsDir = Path.Combine(paths.CacheDirectory, "downloads");
        if (!Directory.Exists(downloadsDir))
        {
            return 0;
        }

        var prefix = $"{pluginId.Trim()}.";
        var cleaned = 0;
        foreach (var file in Directory.EnumerateFiles(downloadsDir))
        {
            var fileName = Path.GetFileName(file);
            if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                TryDeleteFileWithRetries(file))
            {
                cleaned++;
            }
        }

        return cleaned;
    }

    private static bool TryDeleteFileWithRetries(string path, int maxAttempts = 3)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (!File.Exists(path))
            {
                return true;
            }

            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == maxAttempts)
                {
                    return false;
                }

                Thread.Sleep(30 * attempt);
            }
        }

        return !File.Exists(path);
    }

    private PluginRegistryEntry FindUserEntryOrRejectBundled(
        PluginRegistryDocument userRegistry,
        string pluginId,
        string actionVerb)
    {
        var trimmed = pluginId.Trim();
        var userEntry = userRegistry.Plugins.FirstOrDefault(p =>
            string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase));

        if (userEntry is not null)
        {
            return userEntry;
        }

        if (!string.IsNullOrWhiteSpace(_bundledPluginsDirectory))
        {
            var discovered = BundledPluginDiscovery.Discover(_bundledPluginsDirectory);
            var bundledEntry = discovered.Plugins.FirstOrDefault(p =>
                string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase));

            if (bundledEntry is not null)
            {
                throw new PluginRegistryException(
                    $"Plugin '{bundledEntry.Id}' is a read-only bundled plugin and cannot be {actionVerb}. Install a user override with 'dotrack plugin install {bundledEntry.Id}' instead.");
            }
        }

        throw new PluginOperationException($"Plugin '{trimmed}' is not installed.", trimmed);
    }

    private static PluginRegistryEntry FindEntryOrThrow(PluginRegistryDocument registry, string pluginId)
    {
        var trimmed = pluginId.Trim();
        var entry = registry.Plugins.FirstOrDefault(p =>
            string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase));

        return entry ?? throw new PluginOperationException($"Plugin '{trimmed}' is not installed.", trimmed);
    }
}
