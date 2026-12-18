using Dotrack.Abstractions.Commands;

namespace Dotrack.Core.Configuration;

/// <summary>
/// Normalizes configuration keys (mapping <c>__</c> to <c>:</c>) and validates profile names.
/// </summary>
public static class ConfigKeyNormalizer
{
    /// <summary>
    /// Normalizes a configuration key by trimming whitespace and replacing <c>__</c> with <c>:</c>.
    /// </summary>
    /// <param name="rawKey">The raw key string.</param>
    /// <returns>The normalized hierarchical key.</returns>
    public static string NormalizeKey(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            throw new CommandUsageException("Configuration key cannot be empty.", "config", "key");
        }

        var normalized = rawKey.Trim().Replace("__", ":", StringComparison.Ordinal);
        var segments = normalized.Split(':');

        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment))
            {
                throw new CommandUsageException(
                    $"Configuration key '{rawKey}' contains an empty path segment.",
                    "config",
                    "key");
            }
        }

        return string.Join(':', segments.Select(static s => s.Trim()));
    }

    /// <summary>
    /// Converts a hierarchical configuration key into an environment-variable style key
    /// (for example, <c>output:format</c> -> <c>OUTPUT__FORMAT</c>).
    /// </summary>
    /// <param name="key">The configuration key.</param>
    /// <param name="environmentVariablePrefix">Optional environment variable prefix (for example, <c>"DOTRACK_"</c>).</param>
    /// <returns>The formatted environment variable name.</returns>
    public static string ToEnvironmentKey(string key, string? environmentVariablePrefix = null)
    {
        var normalized = NormalizeKey(key);
        var body = normalized
            .Replace(":", "__", StringComparison.Ordinal)
            .Replace("-", "_", StringComparison.Ordinal)
            .ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(environmentVariablePrefix))
        {
            return body;
        }

        var prefix = environmentVariablePrefix.EndsWith('_')
            ? environmentVariablePrefix
            : $"{environmentVariablePrefix}_";

        return $"{prefix.ToUpperInvariant()}{body}";
    }

    /// <summary>
    /// Validates a configuration profile name against path traversal and illegal filename characters.
    /// </summary>
    /// <param name="profileName">The profile name to validate.</param>
    /// <returns>The trimmed valid profile name.</returns>
    public static string ValidateProfileName(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
        {
            throw new CommandUsageException("Profile name cannot be empty.", "config", "--profile");
        }

        var trimmed = profileName.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal) ||
            trimmed.Contains('\\', StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new CommandUsageException(
                $"Invalid profile name '{profileName}'. Profile names must not contain path separators or invalid filename characters.",
                "config",
                "--profile");
        }

        return trimmed;
    }
}
