namespace DotRack.Plugins.Registry;

/// <summary>
/// Built-in top-level host command names that plugins are never allowed to shadow or claim.
/// </summary>
public static class ReservedHostCommands
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "version",
        "config",
        "source",
        "plugin",
        "doctor",
        "completion",
        "__complete",
        "help",
    };

    /// <summary>Gets the read-only set of reserved host top-level command names.</summary>
    public static IReadOnlySet<string> Names => Reserved;

    /// <summary>Determines whether <paramref name="commandToken"/> is a reserved host command name.</summary>
    public static bool IsReserved(string commandToken)
    {
        return !string.IsNullOrWhiteSpace(commandToken) && Reserved.Contains(commandToken.Trim());
    }
}
