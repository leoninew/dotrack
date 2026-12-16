using DotRack.Abstractions.Host;

namespace DotRack.Core.Configuration;

/// <summary>
/// Immutable resolved host directory layout implementing <see cref="IHostPaths"/>,
/// accompanied by provenance metadata describing how each directory was determined.
/// </summary>
public sealed class ResolvedHostPaths : IHostPaths
{
    private readonly HostPlatform _platform;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResolvedHostPaths"/> class.
    /// </summary>
    public ResolvedHostPaths(
        string homeDirectory,
        string homeSource,
        string configDirectory,
        string configSource,
        string dataDirectory,
        string dataSource,
        string cacheDirectory,
        string cacheSource,
        string pluginsDirectory,
        string pluginsSource,
        HostPlatform platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(configDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsDirectory);

        HomeDirectory = homeDirectory;
        HomeSource = homeSource;
        ConfigDirectory = configDirectory;
        ConfigSource = configSource;
        DataDirectory = dataDirectory;
        DataSource = dataSource;
        CacheDirectory = cacheDirectory;
        CacheSource = cacheSource;
        PluginsDirectory = pluginsDirectory;
        PluginsSource = pluginsSource;
        _platform = platform;
    }

    /// <inheritdoc />
    public string HomeDirectory { get; }

    /// <summary>Gets the resolution source for <see cref="HomeDirectory"/>.</summary>
    public string HomeSource { get; }

    /// <inheritdoc />
    public string ConfigDirectory { get; }

    /// <summary>Gets the resolution source for <see cref="ConfigDirectory"/>.</summary>
    public string ConfigSource { get; }

    /// <inheritdoc />
    public string DataDirectory { get; }

    /// <summary>Gets the resolution source for <see cref="DataDirectory"/>.</summary>
    public string DataSource { get; }

    /// <inheritdoc />
    public string CacheDirectory { get; }

    /// <summary>Gets the resolution source for <see cref="CacheDirectory"/>.</summary>
    public string CacheSource { get; }

    /// <inheritdoc />
    public string PluginsDirectory { get; }

    /// <summary>Gets the resolution source for <see cref="PluginsDirectory"/>.</summary>
    public string PluginsSource { get; }

    /// <summary>Gets the full path to the base configuration file (<c>config.json</c>).</summary>
    public string BaseConfigFilePath => HostPathsResolver.CombineForPlatform(_platform, ConfigDirectory, "config.json");

    /// <summary>Gets the directory containing per-profile configuration files.</summary>
    public string ProfilesDirectory => HostPathsResolver.CombineForPlatform(_platform, ConfigDirectory, "profiles");

    /// <summary>
    /// Computes the full path to the configuration file for the specified <paramref name="profileName"/>.
    /// </summary>
    /// <param name="profileName">The validated profile name.</param>
    /// <returns>The profile JSON file path.</returns>
    public string GetProfileConfigFilePath(string profileName)
    {
        var normalized = ConfigKeyNormalizer.ValidateProfileName(profileName);
        return HostPathsResolver.CombineForPlatform(_platform, ProfilesDirectory, $"{normalized}.json");
    }
}
