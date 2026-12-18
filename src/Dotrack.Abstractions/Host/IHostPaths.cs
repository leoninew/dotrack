namespace Dotrack.Abstractions.Host;

/// <summary>
/// Resolves platform-appropriate directories used by the Dotrack host without static entry-assembly coupling.
/// </summary>
public interface IHostPaths
{
    /// <summary>
    /// Gets the root home directory when explicitly overridden (for example via <c>DOTRACK_HOME</c>)
    /// or the primary application data root.
    /// </summary>
    string HomeDirectory { get; }

    /// <summary>
    /// Gets the directory storing configuration files, profiles, sources, and protected credentials.
    /// </summary>
    string ConfigDirectory { get; }

    /// <summary>
    /// Gets the directory storing runtime state such as plugin registry and command index caches.
    /// </summary>
    string DataDirectory { get; }

    /// <summary>
    /// Gets the directory storing temporary and package download caches.
    /// </summary>
    string CacheDirectory { get; }

    /// <summary>
    /// Gets the directory storing installed plugin payloads organized by plugin identifier and version.
    /// </summary>
    string PluginsDirectory { get; }
}
