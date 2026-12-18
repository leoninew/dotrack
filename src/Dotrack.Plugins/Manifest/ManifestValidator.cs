using Dotrack.Abstractions.Host;

namespace Dotrack.Plugins.Manifest;

/// <summary>
/// Result produced by <see cref="ManifestValidator.Validate"/>.
/// </summary>
public sealed class ManifestValidationResult
{
    /// <summary>Initializes a new instance of the <see cref="ManifestValidationResult"/> class.</summary>
    public ManifestValidationResult(IReadOnlyList<string> errors, bool isIncompatibleApi)
    {
        Errors = errors;
        IsIncompatibleApi = isIncompatibleApi;
    }

    /// <summary>Gets a value indicating whether the manifest passed all validation checks.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>Gets a value indicating whether validation failed specifically due to <c>hostApiVersion</c> incompatibility.</summary>
    public bool IsIncompatibleApi { get; }

    /// <summary>Gets the ordered list of diagnostic validation errors.</summary>
    public IReadOnlyList<string> Errors { get; }
}

/// <summary>
/// Validates <see cref="PluginManifest"/> Schema v1 structure, relative path safety, <see cref="HostApiVersion"/>
/// compatibility, top-level command uniqueness, and optional <c>.nuspec</c> identity alignment.
/// </summary>
public static class ManifestValidator
{
    /// <summary>
    /// Validates <paramref name="manifest"/> against Schema v1 and optional host/package expectations.
    /// </summary>
    public static ManifestValidationResult Validate(
        PluginManifest manifest,
        HostApiVersion? hostApiVersion = null,
        string? expectedPackageId = null,
        string? expectedPackageVersion = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var errors = new List<string>();
        var incompatibleApi = false;

        if (manifest.SchemaVersion != PluginManifest.CurrentSchemaVersion)
        {
            errors.Add($"Unsupported schemaVersion '{manifest.SchemaVersion}'. Expected {PluginManifest.CurrentSchemaVersion}.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Id))
        {
            errors.Add("Manifest field 'id' is required.");
        }

        if (string.IsNullOrWhiteSpace(manifest.Version))
        {
            errors.Add("Manifest field 'version' is required.");
        }

        if (!string.IsNullOrWhiteSpace(expectedPackageId) &&
            !string.Equals(manifest.Id?.Trim(), expectedPackageId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Manifest id '{manifest.Id}' does not match package id '{expectedPackageId}'.");
        }

        if (!string.IsNullOrWhiteSpace(expectedPackageVersion) &&
            !string.Equals(manifest.Version?.Trim(), expectedPackageVersion.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Manifest version '{manifest.Version}' does not match package version '{expectedPackageVersion}'.");
        }

        if (!HostApiVersion.TryParse(manifest.HostApiVersion, out var requiredApiVersion))
        {
            errors.Add($"Manifest field 'hostApiVersion' ('{manifest.HostApiVersion}') is missing or not a valid 'Major.Minor' version.");
        }
        else if (hostApiVersion.HasValue && !hostApiVersion.Value.IsCompatibleWith(requiredApiVersion))
        {
            incompatibleApi = true;
            errors.Add($"Plugin requires hostApiVersion '{requiredApiVersion}', which is incompatible with host API version '{hostApiVersion.Value}'.");
        }

        if (manifest.Targets is null || manifest.Targets.Count == 0)
        {
            errors.Add("Manifest must declare at least one target framework under 'targets'.");
        }
        else
        {
            foreach (var (tfm, target) in manifest.Targets)
            {
                if (string.IsNullOrWhiteSpace(tfm))
                {
                    errors.Add("Manifest 'targets' contains an empty target framework key.");
                    continue;
                }

                if (target is null)
                {
                    errors.Add($"Target '{tfm}' entry is null.");
                    continue;
                }

                ValidateRelativePath(target.Assembly, $"targets.{tfm}.assembly", errors);
                ValidateRelativePath(target.DepsFile, $"targets.{tfm}.depsFile", errors);

                if (string.IsNullOrWhiteSpace(target.EntryType))
                {
                    errors.Add($"Target '{tfm}' field 'entryType' is required.");
                }

                if (!IsValidSha256Hex(target.Sha256))
                {
                    errors.Add($"Target '{tfm}' field 'sha256' must be a 64-character hexadecimal SHA-256 string.");
                }
            }
        }

        if (manifest.Commands is not null)
        {
            var seenCommandTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var command in manifest.Commands)
            {
                if (string.IsNullOrWhiteSpace(command.Name))
                {
                    errors.Add("Manifest 'commands' contains an entry with an empty 'name'.");
                    continue;
                }

                var trimmedName = command.Name.Trim();
                if (!seenCommandTokens.Add(trimmedName))
                {
                    errors.Add($"Duplicate top-level command name or alias '{trimmedName}' in manifest.");
                }

                if (command.Aliases is not null)
                {
                    foreach (var alias in command.Aliases)
                    {
                        if (string.IsNullOrWhiteSpace(alias))
                        {
                            errors.Add($"Command '{trimmedName}' contains an empty alias.");
                            continue;
                        }

                        var trimmedAlias = alias.Trim();
                        if (!seenCommandTokens.Add(trimmedAlias))
                        {
                            errors.Add($"Duplicate top-level command alias '{trimmedAlias}' on command '{trimmedName}'.");
                        }
                    }
                }
            }
        }

        if (manifest.Checksum is null)
        {
            errors.Add("Manifest field 'checksum' is required.");
        }
        else
        {
            if (!string.Equals(manifest.Checksum.Algorithm, PluginChecksum.Sha256Algorithm, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Unsupported checksum algorithm '{manifest.Checksum.Algorithm}'. Expected '{PluginChecksum.Sha256Algorithm}'.");
            }

            if (!IsValidSha256Hex(manifest.Checksum.FilesHash))
            {
                errors.Add("Manifest field 'checksum.filesHash' must be a 64-character hexadecimal SHA-256 string.");
            }
        }

        return new ManifestValidationResult(errors, incompatibleApi);
    }

    internal static bool IsSafeRelativeForwardSlashPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (path.StartsWith('/') || path.Contains(':', StringComparison.Ordinal) || Path.IsPathRooted(path))
        {
            return false;
        }

        var segments = path.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 ||
                string.Equals(segment, ".", StringComparison.Ordinal) ||
                string.Equals(segment, "..", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateRelativePath(string? path, string fieldName, List<string> errors)
    {
        if (!IsSafeRelativeForwardSlashPath(path))
        {
            errors.Add($"Manifest field '{fieldName}' ('{path}') must be a safe forward-slash relative path without root or '..' segments.");
        }
    }

    private static bool IsValidSha256Hex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            var isHex = (ch >= '0' && ch <= '9') ||
                        (ch >= 'a' && ch <= 'f') ||
                        (ch >= 'A' && ch <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
