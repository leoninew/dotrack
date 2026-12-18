using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dotrack.Core.Configuration;

/// <summary>
/// Reads and atomically writes nested JSON configuration files with explicit diagnostics for empty or malformed JSON.
/// </summary>
public static class JsonConfigFileStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
    };

    /// <summary>
    /// Loads a JSON configuration file into a flattened case-insensitive dictionary using <c>:</c> key separators.
    /// Returns an empty dictionary when the file does not exist; throws <see cref="ConfigurationFileException"/>
    /// if the file exists but is empty, malformed, or not a JSON object.
    /// </summary>
    /// <param name="filePath">The JSON configuration file path.</param>
    /// <returns>The flattened key-value entries.</returns>
    public static Dictionary<string, string> LoadFlattened(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(filePath))
        {
            return result;
        }

        var content = File.ReadAllText(filePath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new ConfigurationFileException(
                filePath,
                $"Configuration file '{filePath}' is empty. Expected a JSON object '{{}}'.");
        }

        try
        {
            using var document = JsonDocument.Parse(content, ParseOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ConfigurationFileException(
                    filePath,
                    $"Configuration file '{filePath}' must have a JSON object at the root, but found '{document.RootElement.ValueKind}'.");
            }

            FlattenObject(document.RootElement, prefix: null, result);
            return result;
        }
        catch (JsonException ex)
        {
            throw new ConfigurationFileException(
                filePath,
                $"Configuration file '{filePath}' contains malformed JSON: {ex.Message}",
                ex);
        }
    }

    /// <summary>
    /// Atomically updates one or more nested configuration keys in <paramref name="filePath"/>.
    /// </summary>
    /// <param name="filePath">The target JSON file path.</param>
    /// <param name="updates">The normalized key-value pairs to write.</param>
    public static void SetValues(string filePath, IReadOnlyDictionary<string, string> updates)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(updates);

        var root = LoadJsonObjectOrCreate(filePath);

        foreach (var (rawKey, value) in updates)
        {
            var normalizedKey = ConfigKeyNormalizer.NormalizeKey(rawKey);
            var segments = normalizedKey.Split(':');
            SetNestedValue(root, segments, value);
        }

        WriteAtomic(filePath, root);
    }

    /// <summary>
    /// Atomically removes a configuration key (and any resulting empty ancestor objects) from <paramref name="filePath"/>.
    /// </summary>
    /// <param name="filePath">The target JSON file path.</param>
    /// <param name="rawKey">The key to remove.</param>
    /// <returns><see langword="true"/> if the key existed and was removed; otherwise, <see langword="false"/>.</returns>
    public static bool UnsetValue(string filePath, string rawKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var normalizedKey = ConfigKeyNormalizer.NormalizeKey(rawKey);

        if (!File.Exists(filePath))
        {
            return false;
        }

        var root = LoadJsonObjectOrCreate(filePath);
        var segments = normalizedKey.Split(':');
        if (!RemoveNestedValue(root, segments, depth: 0))
        {
            return false;
        }

        WriteAtomic(filePath, root);
        return true;
    }

    /// <summary>
    /// Atomically resets <paramref name="filePath"/> to an empty JSON object <c>{}</c>.
    /// </summary>
    /// <param name="filePath">The target JSON file path.</param>
    public static void Reset(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        WriteAtomic(filePath, new JsonObject());
    }

    private static JsonObject LoadJsonObjectOrCreate(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        var content = File.ReadAllText(filePath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new ConfigurationFileException(
                filePath,
                $"Configuration file '{filePath}' is empty. Expected a JSON object '{{}}'.");
        }

        try
        {
            var node = JsonNode.Parse(content, nodeOptions: null, ParseOptions);
            if (node is not JsonObject jsonObject)
            {
                throw new ConfigurationFileException(
                    filePath,
                    $"Configuration file '{filePath}' must have a JSON object at the root.");
            }

            return jsonObject;
        }
        catch (JsonException ex)
        {
            throw new ConfigurationFileException(
                filePath,
                $"Configuration file '{filePath}' contains malformed JSON: {ex.Message}",
                ex);
        }
    }

    private static void FlattenObject(
        JsonElement element,
        string? prefix,
        Dictionary<string, string> target)
    {
        foreach (var property in element.EnumerateObject())
        {
            var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}:{property.Name}";
            FlattenElement(property.Value, key, target);
        }
    }

    private static void FlattenElement(
        JsonElement element,
        string key,
        Dictionary<string, string> target)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                FlattenObject(element, key, target);
                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    FlattenElement(item, $"{key}:{index.ToString(CultureInfo.InvariantCulture)}", target);
                    index++;
                }

                break;

            case JsonValueKind.String:
                target[key] = element.GetString() ?? string.Empty;
                break;

            case JsonValueKind.True:
                target[key] = "true";
                break;

            case JsonValueKind.False:
                target[key] = "false";
                break;

            case JsonValueKind.Number:
                target[key] = element.GetRawText();
                break;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                break;
        }
    }

    private static void SetNestedValue(JsonObject root, string[] segments, string value)
    {
        var current = root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var segment = segments[i];
            var existingKey = FindExistingPropertyName(current, segment);
            var targetKey = existingKey ?? segment;

            if (current[targetKey] is JsonObject existingChild)
            {
                current = existingChild;
            }
            else
            {
                var nextObject = new JsonObject();
                current[targetKey] = nextObject;
                current = nextObject;
            }
        }

        var leafSegment = segments[^1];
        var existingLeafKey = FindExistingPropertyName(current, leafSegment);
        if (existingLeafKey is not null && !string.Equals(existingLeafKey, leafSegment, StringComparison.Ordinal))
        {
            current.Remove(existingLeafKey);
        }

        current[leafSegment] = JsonValue.Create(value);
    }

    private static bool RemoveNestedValue(JsonObject current, string[] segments, int depth)
    {
        var segment = segments[depth];
        var existingKey = FindExistingPropertyName(current, segment);
        if (existingKey is null)
        {
            return false;
        }

        if (depth == segments.Length - 1)
        {
            return current.Remove(existingKey);
        }

        if (current[existingKey] is not JsonObject childObject)
        {
            return false;
        }

        var removed = RemoveNestedValue(childObject, segments, depth + 1);
        if (removed && childObject.Count == 0)
        {
            current.Remove(existingKey);
        }

        return removed;
    }

    private static string? FindExistingPropertyName(JsonObject obj, string candidate)
    {
        foreach (var kvp in obj)
        {
            if (string.Equals(kvp.Key, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return kvp.Key;
            }
        }

        return null;
    }

    private static void WriteAtomic(string filePath, JsonObject root)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var fileName = Path.GetFileName(filePath);
        var tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $".{fileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = root.ToJsonString(WriteOptions) + "\n";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, filePath, overwrite: true);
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
                    // Best-effort cleanup of temporary file.
                }
            }
        }
    }
}
