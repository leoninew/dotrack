using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dotrack.Plugins.Manifest;

/// <summary>
/// Schema v1 representation of <c>dotrack-plugin.json</c>.
/// </summary>
public sealed class PluginManifest
{
    /// <summary>The supported manifest schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The canonical manifest file name.</summary>
    public const string FileName = "dotrack-plugin.json";

    /// <summary>Gets or sets the manifest schema version (must be <c>1</c>).</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the unique plugin NuGet package identifier.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the semantic version string of the plugin.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets or sets the human-friendly display name.</summary>
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    /// <summary>Gets or sets the plugin description.</summary>
    [JsonPropertyName("description")]
    public string? Description { get; set; }

    /// <summary>Gets or sets the plugin authors.</summary>
    [JsonPropertyName("authors")]
    public IReadOnlyList<string> Authors { get; set; } = [];

    /// <summary>Gets or sets the required host API version string (for example, <c>"0.2"</c>).</summary>
    [JsonPropertyName("hostApiVersion")]
    public string HostApiVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional minimum host semantic version string.</summary>
    [JsonPropertyName("minHostVersion")]
    public string? MinHostVersion { get; set; }

    /// <summary>Gets or sets the target framework mapping (for example, <c>net8.0</c>, <c>net10.0</c>).</summary>
    [JsonPropertyName("targets")]
    public Dictionary<string, PluginTargetEntry> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the top-level commands exported by the plugin for Stage 1 lazy indexing.</summary>
    [JsonPropertyName("commands")]
    public IReadOnlyList<PluginCommandEntry> Commands { get; set; } = [];

    /// <summary>Gets or sets the deterministic payload checksum block.</summary>
    [JsonPropertyName("checksum")]
    public PluginChecksum? Checksum { get; set; }
}

/// <summary>
/// Per-TFM assembly entry inside <see cref="PluginManifest.Targets"/>.
/// </summary>
public sealed class PluginTargetEntry
{
    /// <summary>Gets or sets the relative forward-slash path to the plugin entry assembly.</summary>
    [JsonPropertyName("assembly")]
    public string Assembly { get; set; } = string.Empty;

    /// <summary>Gets or sets the relative forward-slash path to the plugin <c>.deps.json</c> file.</summary>
    [JsonPropertyName("depsFile")]
    public string DepsFile { get; set; } = string.Empty;

    /// <summary>Gets or sets the full CLR type name implementing <c>IDotrackPlugin</c>.</summary>
    [JsonPropertyName("entryType")]
    public string EntryType { get; set; } = string.Empty;

    /// <summary>Gets or sets the lowercase hex SHA-256 hash of <see cref="Assembly"/>.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;
}

/// <summary>
/// Top-level command summary stored in <see cref="PluginManifest.Commands"/>.
/// </summary>
public sealed class PluginCommandEntry
{
    /// <summary>Gets or sets the primary top-level command name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional command aliases.</summary>
    [JsonPropertyName("aliases")]
    public IReadOnlyList<string> Aliases { get; set; } = [];

    /// <summary>Gets or sets the optional command help description.</summary>
    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

/// <summary>
/// Deterministic integrity digest block inside <see cref="PluginManifest"/>.
/// </summary>
public sealed class PluginChecksum
{
    /// <summary>The supported digest algorithm identifier.</summary>
    public const string Sha256Algorithm = "SHA256";

    /// <summary>Gets or sets the hash algorithm (must be <c>"SHA256"</c>).</summary>
    [JsonPropertyName("algorithm")]
    public string Algorithm { get; set; } = Sha256Algorithm;

    /// <summary>Gets or sets the deterministic SHA-256 hash over all payload files.</summary>
    [JsonPropertyName("filesHash")]
    public string FilesHash { get; set; } = string.Empty;
}

/// <summary>
/// Exception thrown when reading or parsing <c>dotrack-plugin.json</c> fails.
/// </summary>
public sealed class ManifestException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ManifestException"/> class.</summary>
    public ManifestException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ManifestException"/> class.</summary>
    public ManifestException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ManifestException"/> class.</summary>
    public ManifestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Serializes and deserializes <see cref="PluginManifest"/> instances cleanly using UTF-8 JSON.
/// </summary>
public static class PluginManifestSerializer
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Serializes a <see cref="PluginManifest"/> to formatted JSON.</summary>
    public static string Serialize(PluginManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, SerializerOptions) + "\n";
    }

    /// <summary>Deserializes a <see cref="PluginManifest"/> from JSON text.</summary>
    public static PluginManifest Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ManifestException("Plugin manifest JSON is empty.");
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<PluginManifest>(json, SerializerOptions);
            if (manifest is null)
            {
                throw new ManifestException("Plugin manifest deserialized to null.");
            }

            // Ensure case-insensitive TFM dictionary regardless of deserializer default.
            manifest.Targets = new Dictionary<string, PluginTargetEntry>(
                manifest.Targets ?? [],
                StringComparer.OrdinalIgnoreCase);
            manifest.Authors ??= [];
            manifest.Commands ??= [];
            return manifest;
        }
        catch (JsonException ex)
        {
            throw new ManifestException($"Plugin manifest contains invalid JSON: {ex.Message}", ex);
        }
    }

    /// <summary>Reads and deserializes a <see cref="PluginManifest"/> from a file path.</summary>
    public static PluginManifest LoadFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new ManifestException($"Plugin manifest file '{filePath}' does not exist.");
        }

        var json = File.ReadAllText(filePath, Encoding.UTF8);
        return Deserialize(json);
    }

    /// <summary>Writes a <see cref="PluginManifest"/> as UTF-8 (no BOM) JSON to a file path.</summary>
    public static void SaveToFile(string filePath, PluginManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(manifest);

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(filePath, Serialize(manifest), Utf8NoBom);
    }
}
