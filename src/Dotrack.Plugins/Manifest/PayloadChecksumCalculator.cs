using System.Security.Cryptography;
using System.Text;

namespace Dotrack.Plugins.Manifest;

/// <summary>
/// Computes deterministic SHA-256 digests for individual plugin files and complete plugin payload trees.
/// </summary>
public static class PayloadChecksumCalculator
{
    /// <summary>
    /// Computes the lowercase 64-character hex SHA-256 hash of a file.
    /// </summary>
    public static string ComputeFileSha256(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ComputeStreamSha256(stream);
    }

    /// <summary>
    /// Computes the lowercase 64-character hex SHA-256 hash of a stream.
    /// </summary>
    public static string ComputeStreamSha256(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// Normalizes a relative payload path to canonical forward-slash form.
    /// </summary>
    public static string NormalizeRelativePath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var normalized = relativePath.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized;
    }

    /// <summary>
    /// Computes the deterministic payload <c>filesHash</c> from a map of relative path -> file SHA-256.
    /// Entries are normalized to forward slashes, exclude root <c>dotrack-plugin.json</c>, and sorted
    /// in ascending <see cref="StringComparer.Ordinal"/> order before hashing.
    /// </summary>
    public static string ComputeFilesHash(IReadOnlyDictionary<string, string> relativePathToFileSha256)
    {
        ArgumentNullException.ThrowIfNull(relativePathToFileSha256);

        var ordered = relativePathToFileSha256
            .Select(static kvp => (Path: NormalizeRelativePath(kvp.Key), Hash: kvp.Value.Trim().ToLowerInvariant()))
            .Where(static item => !string.Equals(item.Path, PluginManifest.FileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static item => item.Path, StringComparer.Ordinal)
            .ToArray();

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, hash) in ordered)
        {
            var lineBytes = Encoding.UTF8.GetBytes($"{path}\n{hash}\n");
            sha.AppendData(lineBytes);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// Computes the deterministic <c>filesHash</c> over all files under <paramref name="rootDirectory"/>,
    /// excluding root <c>dotrack-plugin.json</c> and optional excluded filenames.
    /// </summary>
    public static string ComputeDirectoryFilesHash(
        string rootDirectory,
        Func<string, bool>? includeRelativePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        if (!Directory.Exists(rootDirectory))
        {
            throw new DirectoryNotFoundException($"Plugin directory '{rootDirectory}' does not exist.");
        }

        var fileHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var filePath in Directory.EnumerateFiles(rootDirectory, "*", SearchOption.AllDirectories))
        {
            var relative = NormalizeRelativePath(Path.GetRelativePath(rootDirectory, filePath));
            if (string.Equals(relative, PluginManifest.FileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (includeRelativePath is not null && !includeRelativePath(relative))
            {
                continue;
            }

            fileHashes[relative] = ComputeFileSha256(filePath);
        }

        return ComputeFilesHash(fileHashes);
    }

    /// <summary>
    /// Verifies both the aggregate <c>checksum.filesHash</c> and each target assembly's individual SHA-256
    /// for an unpacked plugin directory.
    /// </summary>
    public static bool VerifyDirectoryIntegrity(
        string rootDirectory,
        PluginManifest manifest,
        out string? failureReason,
        Func<string, bool>? includeRelativePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentNullException.ThrowIfNull(manifest);

        if (manifest.Checksum is null ||
            !string.Equals(manifest.Checksum.Algorithm, PluginChecksum.Sha256Algorithm, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = "Manifest checksum is missing or uses an unsupported algorithm.";
            return false;
        }

        foreach (var (tfm, target) in manifest.Targets)
        {
            var assemblyFullPath = Path.Combine(rootDirectory, target.Assembly.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(assemblyFullPath))
            {
                failureReason = $"Target '{tfm}' assembly '{target.Assembly}' is missing.";
                return false;
            }

            var actualAssemblyHash = ComputeFileSha256(assemblyFullPath);
            if (!string.Equals(actualAssemblyHash, target.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                failureReason = $"Target '{tfm}' assembly '{target.Assembly}' SHA-256 mismatch (expected {target.Sha256}, actual {actualAssemblyHash}).";
                return false;
            }
        }

        var actualFilesHash = ComputeDirectoryFilesHash(rootDirectory, includeRelativePath);
        if (!string.Equals(actualFilesHash, manifest.Checksum.FilesHash, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = $"Payload filesHash mismatch (expected {manifest.Checksum.FilesHash}, actual {actualFilesHash}).";
            return false;
        }

        failureReason = null;
        return true;
    }
}
