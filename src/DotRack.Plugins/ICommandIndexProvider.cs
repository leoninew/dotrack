using DotRack.Abstractions.Host;

namespace DotRack.Plugins;

/// <summary>
/// Provides cached Stage 1 top-level command index entries for enabled plugins without loading plugin assemblies.
/// </summary>
public interface ICommandIndexProvider
{
    /// <summary>
    /// Reads the currently cached top-level command index entries from <paramref name="paths"/>.
    /// </summary>
    /// <param name="paths">The resolved host paths.</param>
    /// <returns>The indexed top-level plugin commands.</returns>
    IReadOnlyList<CommandIndexEntry> GetEntries(IHostPaths paths);
}
