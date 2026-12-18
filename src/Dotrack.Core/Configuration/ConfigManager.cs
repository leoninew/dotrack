namespace Dotrack.Core.Configuration;

/// <summary>
/// Default file-backed implementation of <see cref="IConfigManager"/>.
/// </summary>
public sealed class ConfigManager : IConfigManager
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigManager"/> class.
    /// </summary>
    /// <param name="paths">The resolved host paths.</param>
    /// <param name="snapshot">The merged 5-layer configuration snapshot.</param>
    public ConfigManager(ResolvedHostPaths paths, LayeredConfigurationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(snapshot);

        Paths = paths;
        Snapshot = snapshot;
    }

    /// <inheritdoc />
    public ResolvedHostPaths Paths { get; }

    /// <inheritdoc />
    public LayeredConfigurationSnapshot Snapshot { get; }

    /// <inheritdoc />
    public string GetTargetFilePath(string profileName, bool useBaseConfig)
    {
        return useBaseConfig
            ? Paths.BaseConfigFilePath
            : Paths.GetProfileConfigFilePath(profileName);
    }

    /// <inheritdoc />
    public string Set(string profileName, bool useBaseConfig, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var targetFile = GetTargetFilePath(profileName, useBaseConfig);
        JsonConfigFileStore.SetValues(targetFile, values);
        return targetFile;
    }

    /// <inheritdoc />
    public bool Unset(string profileName, bool useBaseConfig, string key, out string targetFilePath)
    {
        targetFilePath = GetTargetFilePath(profileName, useBaseConfig);
        return JsonConfigFileStore.UnsetValue(targetFilePath, key);
    }

    /// <inheritdoc />
    public string Reset(string profileName, bool useBaseConfig)
    {
        var targetFile = GetTargetFilePath(profileName, useBaseConfig);
        JsonConfigFileStore.Reset(targetFile);
        return targetFile;
    }
}
