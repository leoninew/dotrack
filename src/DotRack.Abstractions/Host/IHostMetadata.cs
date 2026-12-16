namespace DotRack.Abstractions.Host;

/// <summary>
/// Describes the branding, command identity, environment variable prefix, and contract version of a DotRack host.
/// </summary>
public interface IHostMetadata
{
    /// <summary>
    /// Gets the display or application name of the host (for example, <c>DotRack</c>).
    /// </summary>
    string ApplicationName { get; }

    /// <summary>
    /// Gets the CLI executable or tool command name (for example, <c>dotrack</c>).
    /// </summary>
    string CommandName { get; }

    /// <summary>
    /// Gets the environment variable prefix used by the host (for example, <c>DOTRACK_</c>).
    /// </summary>
    string EnvironmentVariablePrefix { get; }

    /// <summary>
    /// Gets the host semantic version string (for example, <c>0.1.0</c>).
    /// </summary>
    string Version { get; }

    /// <summary>
    /// Gets the host-to-plugin contract API version supported by this host.
    /// </summary>
    HostApiVersion HostApiVersion { get; }
}
