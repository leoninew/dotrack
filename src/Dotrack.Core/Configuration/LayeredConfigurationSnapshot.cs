using Microsoft.Extensions.Configuration;

namespace Dotrack.Core.Configuration;

/// <summary>
/// Immutable merged view of all 5 Dotrack configuration layers, including per-key provenance for <c>--show-source</c>.
/// </summary>
public sealed class LayeredConfigurationSnapshot
{
    private readonly Dictionary<string, ConfigEntry> _entries;

    internal LayeredConfigurationSnapshot(
        string activeProfile,
        string activeProfileSource,
        Dictionary<string, ConfigEntry> entries,
        IConfigurationRoot configuration)
    {
        ActiveProfile = activeProfile;
        ActiveProfileSource = activeProfileSource;
        _entries = entries;
        Configuration = configuration;
    }

    /// <summary>Gets the resolved active profile name.</summary>
    public string ActiveProfile { get; }

    /// <summary>Gets the layer source that selected <see cref="ActiveProfile"/>.</summary>
    public string ActiveProfileSource { get; }

    /// <summary>Gets the standard <see cref="IConfigurationRoot"/> built from the merged entries.</summary>
    public IConfigurationRoot Configuration { get; }

    /// <summary>Gets all effective entries keyed case-insensitively by normalized configuration key.</summary>
    public IReadOnlyDictionary<string, ConfigEntry> Entries => _entries;

    /// <summary>
    /// Attempts to retrieve the effective <see cref="ConfigEntry"/> for <paramref name="rawKey"/>.
    /// </summary>
    /// <param name="rawKey">The key to look up (supports <c>:</c> or <c>__</c>).</param>
    /// <param name="entry">When found, contains the effective entry with source metadata.</param>
    /// <returns><see langword="true"/> if the key exists; otherwise, <see langword="false"/>.</returns>
    public bool TryGet(string rawKey, out ConfigEntry? entry)
    {
        var normalized = ConfigKeyNormalizer.NormalizeKey(rawKey);
        return _entries.TryGetValue(normalized, out entry);
    }

    /// <summary>
    /// Returns all effective entries sorted deterministically by key (<see cref="StringComparer.OrdinalIgnoreCase"/>).
    /// </summary>
    public IReadOnlyList<ConfigEntry> GetOrderedEntries()
    {
        return _entries.Values
            .OrderBy(static e => e.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
