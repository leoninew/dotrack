using DotRack.Abstractions.Host;

namespace DotRack.Plugins;

/// <summary>
/// M1 no-op implementation of <see cref="ICommandIndexProvider"/> returning an empty index.
/// Replaced by the file-backed command index cache in M2.
/// </summary>
public sealed class NullCommandIndexProvider : ICommandIndexProvider
{
    /// <summary>Gets a shared singleton instance.</summary>
    public static NullCommandIndexProvider Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<CommandIndexEntry> GetEntries(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return [];
    }
}
