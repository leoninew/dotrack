using System.Text;
using System.Text.Json;
using Microsoft.Build.Framework;

namespace Dotrack.Sdk.Tasks;

/// <summary>
/// Outer-pack MSBuild task that merges per-TFM local <c>dotrack-plugin.json</c> manifests into the
/// package-root <c>dotrack-plugin.json</c> and computes the deterministic aggregate <c>checksum.filesHash</c>
/// across all payload files entering the <c>.nupkg</c>.
/// </summary>
public sealed class AssembleDotrackPackageTask : Microsoft.Build.Utilities.Task
{
    /// <summary>Gets or sets all <c>_PackageFiles</c> entering the NuGet package.</summary>
    [Required]
    public ITaskItem[] PackageFiles { get; set; } = [];

    /// <summary>Gets or sets the NuGet package identifier.</summary>
    [Required]
    public string PackageId { get; set; } = string.Empty;

    /// <summary>Gets or sets the NuGet package semantic version.</summary>
    [Required]
    public string PackageVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the destination path for the assembled package-root <c>dotrack-plugin.json</c>.</summary>
    [Required]
    public string OutputManifestPath { get; set; } = string.Empty;

    /// <inheritdoc />
    public override bool Execute()
    {
        try
        {
            var payloadFileHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            var tfmSourceDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in PackageFiles)
            {
                var fullPath = item.GetMetadata("FullPath");
                if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
                {
                    continue;
                }

                var rawPackagePath = item.GetMetadata("PackagePath");
                var packageEntryPath = ResolvePackageEntryPath(fullPath, rawPackagePath);

                // Only files under dotrack/** belong to the unpacked plugin runtime payload;
                // ignore package-root metadata files such as README.md, icon.png, or dotrack-plugin.json.
                if (!packageEntryPath.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Compute exact SHA-256 of every file entering the dotrack/** payload.
                payloadFileHashes[packageEntryPath] = SdkManifestHelpers.ComputeFileSha256(fullPath);

                // Discover the source output directory for each dotrack/<tfm>/ root file.
                if (TryParseTopLevelTfm(packageEntryPath, out var tfm))
                {
                    var sourceDir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(sourceDir) && !tfmSourceDirs.ContainsKey(tfm))
                    {
                        tfmSourceDirs[tfm] = sourceDir;
                    }
                }
            }

            if (tfmSourceDirs.Count == 0)
            {
                Log.LogError(
                    "DOTRACK006",
                    null,
                    null,
                    null,
                    0,
                    0,
                    0,
                    0,
                    "No plugin payload files were collected under 'dotrack/<tfm>/' for package '{0}'.",
                    PackageId);
                return false;
            }

            SdkPluginManifest? assembled = null;

            foreach (var (tfm, sourceDir) in tfmSourceDirs.OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
            {
                var localManifestPath = Path.Combine(sourceDir, SdkManifestHelpers.ManifestFileName);
                if (!File.Exists(localManifestPath))
                {
                    Log.LogError(
                        "DOTRACK007",
                        null,
                        null,
                        null,
                        0,
                        0,
                        0,
                        0,
                        "Expected per-TFM manifest '{0}' for target framework '{1}' was not found.",
                        localManifestPath,
                        tfm);
                    return false;
                }

                var localJson = File.ReadAllText(localManifestPath, Encoding.UTF8);
                var localManifest = JsonSerializer.Deserialize<SdkPluginManifest>(localJson, SdkManifestHelpers.JsonOptions);
                if (localManifest is null || !localManifest.Targets.TryGetValue(tfm, out var localTarget))
                {
                    Log.LogError(
                        "DOTRACK007",
                        null,
                        null,
                        null,
                        0,
                        0,
                        0,
                        0,
                        "Per-TFM manifest '{0}' does not contain target entry '{1}'.",
                        localManifestPath,
                        tfm);
                    return false;
                }

                assembled ??= new SdkPluginManifest
                {
                    SchemaVersion = 1,
                    Id = PackageId.Trim(),
                    Version = PackageVersion.Trim(),
                    DisplayName = localManifest.DisplayName,
                    Description = localManifest.Description,
                    Authors = localManifest.Authors,
                    HostApiVersion = localManifest.HostApiVersion,
                    MinHostVersion = localManifest.MinHostVersion,
                    Commands = localManifest.Commands,
                };

                var packageAssemblyPath = $"dotrack/{tfm}/{SdkManifestHelpers.NormalizeRelativePath(localTarget.Assembly)}";
                var packageDepsPath = $"dotrack/{tfm}/{SdkManifestHelpers.NormalizeRelativePath(localTarget.DepsFile)}";

                if (!payloadFileHashes.TryGetValue(packageAssemblyPath, out var packedAssemblySha))
                {
                    Log.LogError(
                        "DOTRACK008",
                        null,
                        null,
                        null,
                        0,
                        0,
                        0,
                        0,
                        "Target assembly '{0}' is missing from collected package payload.",
                        packageAssemblyPath);
                    return false;
                }

                if (!payloadFileHashes.ContainsKey(packageDepsPath))
                {
                    Log.LogError(
                        "DOTRACK008",
                        null,
                        null,
                        null,
                        0,
                        0,
                        0,
                        0,
                        "Target dependency file '{0}' is missing from collected package payload.",
                        packageDepsPath);
                    return false;
                }

                assembled.Targets[tfm] = new SdkPluginTargetEntry
                {
                    Assembly = packageAssemblyPath,
                    DepsFile = packageDepsPath,
                    EntryType = localTarget.EntryType,
                    Sha256 = packedAssemblySha,
                };
            }

            assembled!.Checksum = new SdkPluginChecksum
            {
                Algorithm = "SHA256",
                FilesHash = SdkManifestHelpers.ComputeFilesHash(
                    payloadFileHashes.Select(static kvp => (kvp.Key, kvp.Value))),
            };

            var outputDir = Path.GetDirectoryName(OutputManifestPath);
            if (!string.IsNullOrEmpty(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            var json = JsonSerializer.Serialize(assembled, SdkManifestHelpers.JsonOptions) + "\n";
            File.WriteAllText(OutputManifestPath, json, SdkManifestHelpers.Utf8NoBom);

            Log.LogMessage(
                MessageImportance.Low,
                "Assembled Dotrack package manifest '{0}' covering {1} target(s) and {2} payload file(s).",
                OutputManifestPath,
                assembled.Targets.Count,
                payloadFileHashes.Count);
            return true;
        }
        catch (Exception ex)
        {
            Log.LogErrorFromException(ex, showStackTrace: true);
            return false;
        }
    }

    private static string ResolvePackageEntryPath(string fullPath, string? rawPackagePath)
    {
        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(rawPackagePath))
        {
            return fileName;
        }

        // PackagePath may contain multiple semicolon-separated paths; pick the first dotrack/ path or first entry.
        var segments = rawPackagePath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var chosen = segments.FirstOrDefault(static s =>
            s.Replace('\\', '/').StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase))
            ?? segments[0];

        var normalized = chosen.Replace('\\', '/').TrimStart('/');
        if (normalized.EndsWith('/') ||
            !Path.HasExtension(normalized) ||
            !string.Equals(Path.GetFileName(normalized), fileName, StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.TrimEnd('/');
            return normalized.Length == 0 ? fileName : $"{normalized}/{fileName}";
        }

        return normalized;
    }

    private static bool TryParseTopLevelTfm(string packageEntryPath, out string tfm)
    {
        // Matches "dotrack/<tfm>/<file>" (exactly 3 segments -> direct child of dotrack/<tfm>/)
        var parts = packageEntryPath.Split('/');
        if (parts.Length == 3 &&
            string.Equals(parts[0], "dotrack", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(parts[1]))
        {
            tfm = parts[1];
            return true;
        }

        tfm = string.Empty;
        return false;
    }
}
