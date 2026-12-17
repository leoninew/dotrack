using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotRack.Sdk.Tasks;

internal sealed class SdkPluginManifest
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("authors")]
    public List<string> Authors { get; set; } = [];

    [JsonPropertyName("hostApiVersion")]
    public string HostApiVersion { get; set; } = "0.2";

    [JsonPropertyName("minHostVersion")]
    public string? MinHostVersion { get; set; }

    [JsonPropertyName("targets")]
    public Dictionary<string, SdkPluginTargetEntry> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("commands")]
    public List<SdkPluginCommandEntry> Commands { get; set; } = [];

    [JsonPropertyName("checksum")]
    public SdkPluginChecksum Checksum { get; set; } = new();
}

internal sealed class SdkPluginTargetEntry
{
    [JsonPropertyName("assembly")]
    public string Assembly { get; set; } = string.Empty;

    [JsonPropertyName("depsFile")]
    public string DepsFile { get; set; } = string.Empty;

    [JsonPropertyName("entryType")]
    public string EntryType { get; set; } = string.Empty;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class SdkPluginCommandEntry
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("aliases")]
    public List<string> Aliases { get; set; } = [];

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

internal sealed class SdkPluginChecksum
{
    [JsonPropertyName("algorithm")]
    public string Algorithm { get; set; } = "SHA256";

    [JsonPropertyName("filesHash")]
    public string FilesHash { get; set; } = string.Empty;
}

internal static class SdkManifestHelpers
{
    public const string ManifestFileName = "dotrack-plugin.json";

    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static readonly HashSet<string> SharedWhitelistDlls = new(StringComparer.OrdinalIgnoreCase)
    {
        "DotRack.Abstractions.dll",
        "Microsoft.Extensions.DependencyInjection.Abstractions.dll",
        "Microsoft.Extensions.Configuration.Abstractions.dll",
        "Microsoft.Extensions.Logging.Abstractions.dll",
        "Microsoft.Extensions.Primitives.dll",
    };

    public static readonly HashSet<string> ForbiddenHostInternalAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "DotRack.Core",
        "DotRack.Plugins",
        "DotRack.Host",
    };

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string NormalizeRelativePath(string path)
    {
        var normalized = path.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized.TrimStart('/');
    }

    public static string ComputeFilesHash(IEnumerable<(string RelativePath, string FileSha256)> entries)
    {
        var ordered = entries
            .Select(static item => (Path: NormalizeRelativePath(item.RelativePath), Hash: item.FileSha256.Trim().ToLowerInvariant()))
            .Where(static item => !string.Equals(item.Path, ManifestFileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static item => item.Path, StringComparer.Ordinal)
            .ToArray();

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, hash) in ordered)
        {
            var line = Encoding.UTF8.GetBytes($"{path}\n{hash}\n");
            sha.AppendData(line);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
}
