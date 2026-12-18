using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dotrack.Abstractions.Host;

namespace Dotrack.Plugins.Sources;

/// <summary>
/// Manages atomic persistence of Dotrack-owned NuGet sources at <c>&lt;ConfigDir&gt;/sources.json</c>.
/// Automatically seeds the default public <c>nuget.org</c> source on first load and enforces zero plaintext secret storage.
/// </summary>
public sealed class PluginSourceStore
{
    /// <summary>Canonical filename inside <c>&lt;ConfigDir&gt;</c>.</summary>
    public const string FileName = "sources.json";

    /// <summary>Default public NuGet source name.</summary>
    public const string DefaultNuGetOrgName = "nuget.org";

    /// <summary>Default public NuGet V3 feed URL.</summary>
    public const string DefaultNuGetOrgUrl = "https://api.nuget.org/v3/index.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    /// <summary>Gets the full path to <c>&lt;ConfigDir&gt;/sources.json</c>.</summary>
    public static string GetFilePath(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.ConfigDirectory, FileName);
    }

    /// <summary>
    /// Normalizes a source name into an uppercase environment-variable identifier
    /// (replacing any character outside <c>[A-Z0-9]</c> with <c>_</c>).
    /// </summary>
    public static string NormalizeNameForEnv(string sourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        var upper = sourceName.Trim().ToUpperInvariant();
        var chars = new char[upper.Length];

        for (var i = 0; i < upper.Length; i++)
        {
            var c = upper[i];
            chars[i] = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ? c : '_';
        }

        return new string(chars);
    }

    /// <summary>
    /// Validates that a <c>secretRef</c> value is strictly a safe reference (<c>env:&lt;VAR&gt;</c> or <c>store:&lt;name&gt;</c>)
    /// and never a raw secret.
    /// </summary>
    public static string ValidateSecretRef(string secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
        {
            throw new SourceOperationException("Secret reference cannot be empty.");
        }

        var trimmed = secretRef.Trim();
        if (trimmed.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
        {
            var varName = trimmed[4..].Trim();
            if (string.IsNullOrWhiteSpace(varName))
            {
                throw new SourceOperationException("Environment secret reference must specify a variable name (for example, 'env:CORP_NUGET_PAT').");
            }

            return $"env:{varName}";
        }

        if (trimmed.StartsWith("store:", StringComparison.OrdinalIgnoreCase))
        {
            var key = trimmed[6..].Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new SourceOperationException("Credential store secret reference must specify a key.");
            }

            return $"store:{key}";
        }

        throw new SourceOperationException(
            "Invalid secretRef. Only 'env:<ENV_VAR>' or 'store:<sourceName>' references are permitted in sources.json; plaintext secrets are forbidden.");
    }

    /// <summary>
    /// Loads <c>sources.json</c>. On first load when the file does not yet exist, automatically initializes
    /// and atomically persists the default public <c>nuget.org</c> source.
    /// </summary>
    public PluginSourceDocument Load(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var path = GetFilePath(paths);

        if (!File.Exists(path))
        {
            var initial = new PluginSourceDocument
            {
                SchemaVersion = PluginSourceDocument.CurrentSchemaVersion,
                Sources =
                [
                    new PluginSourceEntry
                    {
                        Name = DefaultNuGetOrgName,
                        Url = DefaultNuGetOrgUrl,
                        Enabled = true,
                        ProtocolVersion = 3,
                        AuthType = PluginSourceAuthType.None,
                        AddedAtUtc = DateTimeOffset.UtcNow,
                    },
                ],
            };
            Save(paths, initial);
            return initial;
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new SourceOperationException($"Sources configuration file '{path}' is empty.");
        }

        try
        {
            var doc = JsonSerializer.Deserialize<PluginSourceDocument>(json, JsonOptions);
            if (doc is null)
            {
                throw new SourceOperationException($"Sources configuration file '{path}' deserialized to null.");
            }

            doc.Sources ??= [];
            return doc;
        }
        catch (JsonException ex)
        {
            throw new SourceOperationException($"Sources configuration file '{path}' contains malformed JSON: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Atomically persists <paramref name="document"/> to <c>&lt;ConfigDir&gt;/sources.json</c>.
    /// </summary>
    public void Save(IHostPaths paths, PluginSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(document);

        foreach (var entry in document.Sources)
        {
            if (!string.IsNullOrWhiteSpace(entry.SecretRef))
            {
                entry.SecretRef = ValidateSecretRef(entry.SecretRef);
            }
        }

        var targetPath = GetFilePath(paths);
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $".{FileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = JsonSerializer.Serialize(document, JsonOptions) + "\n";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    /// <summary>
    /// Validates that <paramref name="entry"/> is well-formed and does not collide with an existing source in <c>sources.json</c>.
    /// </summary>
    public void ValidateNewEntry(IHostPaths paths, PluginSourceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            throw new SourceOperationException("Source name cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(entry.Url))
        {
            throw new SourceOperationException("Source URL or directory path cannot be empty.");
        }

        if (entry.ProtocolVersion is not (2 or 3))
        {
            throw new SourceOperationException($"Unsupported NuGet protocol version '{entry.ProtocolVersion}'. Expected 2 or 3.");
        }

        if (!string.IsNullOrWhiteSpace(entry.SecretRef))
        {
            _ = ValidateSecretRef(entry.SecretRef);
        }

        var doc = Load(paths);
        var trimmedName = entry.Name.Trim();
        if (doc.Sources.Any(s => string.Equals(s.Name, trimmedName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new SourceOperationException($"Source '{trimmedName}' already exists.");
        }
    }

    /// <summary>Adds a new NuGet source after validating uniqueness, URL/path, protocol, and secretRef safety.</summary>
    public PluginSourceEntry Add(IHostPaths paths, PluginSourceEntry entry)
    {
        ValidateNewEntry(paths, entry);

        entry.Name = entry.Name.Trim();
        entry.Url = entry.Url.Trim();
        entry.Username = string.IsNullOrWhiteSpace(entry.Username) ? null : entry.Username.Trim();
        entry.SecretRef = string.IsNullOrWhiteSpace(entry.SecretRef) ? null : ValidateSecretRef(entry.SecretRef);
        entry.ApiKeyHeaderName = string.IsNullOrWhiteSpace(entry.ApiKeyHeaderName) ? null : entry.ApiKeyHeaderName.Trim();

        var doc = Load(paths);
        doc.Sources.Add(entry);
        Save(paths, doc);
        return entry;
    }

    /// <summary>Removes a source by name from <c>sources.json</c>.</summary>
    public PluginSourceEntry Remove(IHostPaths paths, string name)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var doc = Load(paths);
        var trimmed = name.Trim();
        var existing = doc.Sources.FirstOrDefault(s => string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? throw new SourceOperationException($"Source '{trimmed}' was not found.");

        doc.Sources.Remove(existing);
        Save(paths, doc);
        return existing;
    }

    /// <summary>Enables or disables a configured source.</summary>
    public PluginSourceEntry SetEnabled(IHostPaths paths, string name, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var doc = Load(paths);
        var trimmed = name.Trim();
        var existing = doc.Sources.FirstOrDefault(s => string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? throw new SourceOperationException($"Source '{trimmed}' was not found.");

        existing.Enabled = enabled;
        Save(paths, doc);
        return existing;
    }

    /// <summary>Lists all Dotrack-managed sources.</summary>
    public IReadOnlyList<PluginSourceEntry> List(IHostPaths paths)
    {
        return Load(paths).Sources;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
