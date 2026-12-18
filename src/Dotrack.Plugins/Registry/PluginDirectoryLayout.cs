using Dotrack.Abstractions.Host;

namespace Dotrack.Plugins.Registry;

/// <summary>
/// Resolves canonical plugin storage paths under <see cref="IHostPaths"/> while blocking path traversal.
/// </summary>
public static class PluginDirectoryLayout
{
    /// <summary>The plugin registry filename.</summary>
    public const string RegistryFileName = "plugins.json";

    /// <summary>The top-level command index cache filename.</summary>
    public const string CommandIndexFileName = "command-index.json";

    /// <summary>Gets the full path to <c>&lt;DataDir&gt;/plugins.json</c>.</summary>
    public static string GetRegistryFilePath(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.DataDirectory, RegistryFileName);
    }

    /// <summary>Gets the full path to <c>&lt;DataDir&gt;/command-index.json</c>.</summary>
    public static string GetCommandIndexFilePath(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.DataDirectory, CommandIndexFileName);
    }

    /// <summary>Gets the root directory for a plugin under <c>&lt;PluginsDirectory&gt;/&lt;id&gt;</c>.</summary>
    public static string GetPluginRootDirectory(IHostPaths paths, string pluginId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var safeId = ValidatePathSegment(pluginId, nameof(pluginId));
        return Path.Combine(paths.PluginsDirectory, safeId);
    }

    /// <summary>Gets the versioned isolated directory <c>&lt;PluginsDirectory&gt;/&lt;id&gt;/&lt;version&gt;</c>.</summary>
    public static string GetPluginVersionDirectory(IHostPaths paths, string pluginId, string version)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var safeId = ValidatePathSegment(pluginId, nameof(pluginId));
        var safeVersion = ValidatePathSegment(version, nameof(version));
        return Path.Combine(paths.PluginsDirectory, safeId, safeVersion);
    }

    /// <summary>Validates that a plugin id or version segment cannot escape its parent directory.</summary>
    public static string ValidatePathSegment(string segment, string paramName)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            throw new ArgumentException($"Path segment '{paramName}' cannot be empty.", paramName);
        }

        var trimmed = segment.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal) ||
            trimmed.Contains('\\', StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Equals(".", StringComparison.Ordinal) ||
            trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException(
                $"Invalid path segment '{segment}' for '{paramName}'. Path separators and traversal sequences are not allowed.",
                paramName);
        }

        return trimmed;
    }
}
