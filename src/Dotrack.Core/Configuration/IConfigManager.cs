namespace Dotrack.Core.Configuration;

/// <summary>
/// Provides runtime access to the merged 5-layer configuration snapshot and atomic mutations of configuration files.
/// </summary>
public interface IConfigManager
{
    /// <summary>Gets the resolved host paths with provenance metadata.</summary>
    ResolvedHostPaths Paths { get; }

    /// <summary>Gets the effective 5-layer configuration snapshot for the current invocation.</summary>
    LayeredConfigurationSnapshot Snapshot { get; }

    /// <summary>
    /// Resolves the JSON file path targeted for writes (<c>config.json</c> when <paramref name="useBaseConfig"/> is true;
    /// otherwise <c>profiles/&lt;profile&gt;.json</c>).
    /// </summary>
    string GetTargetFilePath(string profileName, bool useBaseConfig);

    /// <summary>
    /// Atomically sets one or more configuration entries in the target layer file.
    /// </summary>
    string Set(string profileName, bool useBaseConfig, IReadOnlyDictionary<string, string> values);

    /// <summary>
    /// Atomically removes a key from the target layer file.
    /// </summary>
    bool Unset(string profileName, bool useBaseConfig, string key, out string targetFilePath);

    /// <summary>
    /// Atomically resets the target layer file to an empty JSON object.
    /// </summary>
    string Reset(string profileName, bool useBaseConfig);
}
