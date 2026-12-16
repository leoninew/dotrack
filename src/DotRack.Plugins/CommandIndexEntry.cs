namespace DotRack.Plugins;

/// <summary>
/// Lightweight top-level command index entry read from the plugin command index cache during Stage 1
/// without loading any plugin assembly or creating an <c>AssemblyLoadContext</c>.
/// </summary>
/// <param name="Name">The primary top-level command name.</param>
/// <param name="PluginId">The owning plugin package identifier.</param>
/// <param name="Description">Optional help description from the plugin manifest.</param>
/// <param name="Aliases">Optional top-level command aliases.</param>
public sealed record CommandIndexEntry(
    string Name,
    string PluginId,
    string? Description = null,
    IReadOnlyList<string>? Aliases = null);
