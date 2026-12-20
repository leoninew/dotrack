using Dotrack.Plugins.Sources;

namespace Dotrack.Plugins.Diagnostics;

/// <summary>
/// Checks host directory existence/read-write accessibility and POSIX <c>0600</c> permissions on <c>credentials.json</c>.
/// </summary>
public sealed class EnvironmentAndPathsDoctorCheck(
    IFilePermissionProvider? permissionProvider = null,
    string? bundledPluginsDirectory = null,
    string? bundledDefaultsDirectory = null) : IDoctorCheck
{
    private readonly IFilePermissionProvider _permissions = permissionProvider ?? OsFilePermissionProvider.Instance;
    private readonly string? _bundledPluginsDirectory = string.IsNullOrWhiteSpace(bundledPluginsDirectory) ? null : bundledPluginsDirectory.Trim();
    private readonly string? _bundledDefaultsDirectory = string.IsNullOrWhiteSpace(bundledDefaultsDirectory) ? null : bundledDefaultsDirectory.Trim();

    /// <inheritdoc />
    public string Category => "environment";

    /// <inheritdoc />
    public Task<IReadOnlyList<DoctorCheckResult>> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<DoctorCheckResult>
        {
            CheckDirectory("paths.home", "HomeDirectory", context.Paths.HomeDirectory),
            CheckDirectory("paths.config", "ConfigDirectory", context.Paths.ConfigDirectory),
            CheckDirectory("paths.data", "DataDirectory", context.Paths.DataDirectory),
            CheckDirectory("paths.cache", "CacheDirectory", context.Paths.CacheDirectory),
            CheckDirectory("paths.plugins", "PluginsDirectory", context.Paths.PluginsDirectory),
            CheckCredentialsPermissions(context),
        };

        if (!string.IsNullOrWhiteSpace(_bundledDefaultsDirectory) && Directory.Exists(_bundledDefaultsDirectory))
        {
            var bundledConfigPath = Path.Combine(_bundledDefaultsDirectory, "config.json");
            results.Add(new DoctorCheckResult(
                Category,
                "paths.bundled-defaults",
                DoctorCheckStatus.Pass,
                File.Exists(bundledConfigPath)
                    ? $"Bundled defaults directory '{_bundledDefaultsDirectory}' detected (config.json present, read-only)."
                    : $"Bundled defaults directory '{_bundledDefaultsDirectory}' detected (no config.json).",
                Details: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["path"] = _bundledDefaultsDirectory,
                    ["hasConfig"] = File.Exists(bundledConfigPath) ? "true" : "false",
                }));
        }

        if (!string.IsNullOrWhiteSpace(_bundledPluginsDirectory) && Directory.Exists(_bundledPluginsDirectory))
        {
            results.Add(new DoctorCheckResult(
                Category,
                "paths.bundled-plugins",
                DoctorCheckStatus.Pass,
                $"Bundled plugins directory '{_bundledPluginsDirectory}' detected (read-only).",
                Details: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["path"] = _bundledPluginsDirectory,
                }));
        }

        return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
    }

    private DoctorCheckResult CheckDirectory(string checkName, string label, string path)
    {
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["path"] = path,
        };

        if (File.Exists(path))
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"{label} '{path}' is a file instead of a directory.",
                Remediation: $"Remove or relocate the file at '{path}' or point DOTRACK_HOME to a valid directory.",
                Details: details);
        }

        if (Directory.Exists(path))
        {
            return ProbeWritableDirectory(checkName, label, path, exists: true, details);
        }

        // Directory not yet initialized on a fresh home; verify nearest existing ancestor is writable.
        var ancestor = FindNearestExistingAncestor(path);
        if (ancestor is null)
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"{label} '{path}' does not exist and no existing parent directory was found.",
                Remediation: $"Create '{path}' or configure a valid DOTRACK_HOME path.",
                Details: details);
        }

        details["nearestExistingParent"] = ancestor;
        return ProbeWritableDirectory(checkName, label, ancestor, exists: false, details, originalPath: path);
    }

    private DoctorCheckResult ProbeWritableDirectory(
        string checkName,
        string label,
        string probeDir,
        bool exists,
        Dictionary<string, string> details,
        string? originalPath = null)
    {
        var probeFile = Path.Combine(probeDir, $".dotrack-doctor-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            _ = Directory.EnumerateFileSystemEntries(probeDir).Take(1).ToArray();
            using (var stream = new FileStream(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0);
            }

            File.Delete(probeFile);
            details["state"] = exists ? "exists-rw" : "not-created-parent-rw";

            var msg = exists
                ? $"{label} '{probeDir}' exists and is readable/writable."
                : $"{label} '{originalPath}' is not initialized yet (parent '{probeDir}' is writable).";

            return new DoctorCheckResult(Category, checkName, DoctorCheckStatus.Pass, msg, Details: details);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            details["error"] = ex.Message;
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"{label} '{originalPath ?? probeDir}' is not readable/writable: {ex.Message}",
                Remediation: $"Check filesystem permissions on '{probeDir}' or redirect DOTRACK_HOME to a writable directory.",
                Details: details);
        }
        finally
        {
            if (File.Exists(probeFile))
            {
                try
                {
                    File.Delete(probeFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort probe cleanup.
                }
            }
        }
    }

    private DoctorCheckResult CheckCredentialsPermissions(DoctorContext context)
    {
        var credFile = CrossPlatformCredentialStore.GetFilePath(context.Paths);
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["path"] = credFile,
        };

        if (!File.Exists(credFile))
        {
            return new DoctorCheckResult(
                Category,
                "credentials.permissions",
                DoctorCheckStatus.Pass,
                "No local credentials.json file present.",
                Details: details);
        }

        if (_permissions.SupportsPosixModes &&
            _permissions.HasOverlyPermissiveMode(credFile, out var modeDesc))
        {
            details["mode"] = modeDesc ?? "broad";
            return new DoctorCheckResult(
                Category,
                "credentials.permissions",
                DoctorCheckStatus.Warn,
                $"Credentials file '{credFile}' has overly permissive POSIX permissions ({modeDesc ?? "broad"}).",
                Remediation: $"Run 'chmod 600 \"{credFile}\"' to restrict access to the current user.",
                Details: details);
        }

        return new DoctorCheckResult(
            Category,
            "credentials.permissions",
            DoctorCheckStatus.Pass,
            $"Credentials file '{credFile}' permissions are properly restricted.",
            Details: details);
    }

    private static string? FindNearestExistingAncestor(string path)
    {
        var current = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(current))
        {
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                return Directory.Exists(current) ? current : null;
            }

            if (Directory.Exists(parent))
            {
                return parent;
            }

            current = parent;
        }

        return null;
    }
}
