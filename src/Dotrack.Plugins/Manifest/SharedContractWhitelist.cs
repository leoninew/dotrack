namespace Dotrack.Plugins.Manifest;

/// <summary>
/// Defines the explicit 5-assembly shared contract whitelist delegated to the host default
/// <c>AssemblyLoadContext</c> and stripped from plugin <c>dotrack/&lt;tfm&gt;/</c> payloads.
/// </summary>
public static class SharedContractWhitelist
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "Dotrack.Abstractions",
        "Microsoft.Extensions.DependencyInjection.Abstractions",
        "Microsoft.Extensions.Configuration.Abstractions",
        "Microsoft.Extensions.Logging.Abstractions",
        "Microsoft.Extensions.Primitives",
    };

    /// <summary>
    /// Gets the read-only set of shared assembly simple names (without <c>.dll</c> extension).
    /// </summary>
    public static IReadOnlySet<string> AssemblyNames => Names;

    /// <summary>
    /// Determines whether the specified assembly simple name (with or without <c>.dll</c>) belongs to the shared whitelist.
    /// </summary>
    public static bool IsShared(string assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        var normalized = assemblyName.Trim();
        if (normalized.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return Names.Contains(normalized);
    }
}
