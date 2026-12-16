using System.Reflection;
using DotRack.Abstractions.Host;

namespace DotRack.Core.Hosting;

/// <summary>
/// Immutable default implementation of <see cref="IHostMetadata"/> for DotRack and white-label hosts.
/// Does not depend on <c>Assembly.GetEntryAssembly()</c>.
/// </summary>
public sealed record HostMetadata : IHostMetadata
{
    private static readonly string CoreDefaultVersion = ResolveCoreVersion();

    /// <summary>Gets the display or application name of the host.</summary>
    public string ApplicationName { get; init; } = "DotRack";

    /// <summary>Gets the CLI executable or tool command name.</summary>
    public string CommandName { get; init; } = "dotrack";

    /// <summary>Gets the environment variable prefix used by the host.</summary>
    public string EnvironmentVariablePrefix { get; init; } = "DOTRACK_";

    /// <summary>Gets the host semantic version string.</summary>
    public string Version { get; init; } = CoreDefaultVersion;

    /// <summary>Gets the supported host-to-plugin contract API version.</summary>
    public HostApiVersion HostApiVersion { get; init; } = HostApiVersion.Current;

    private static string ResolveCoreVersion()
    {
        var assembly = typeof(HostMetadata).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+', StringComparison.Ordinal);
            return plusIndex > 0 ? informational[..plusIndex] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    }
}
