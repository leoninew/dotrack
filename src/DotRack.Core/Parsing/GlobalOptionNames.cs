namespace DotRack.Core.Parsing;

/// <summary>
/// Canonical long option names reserved for DotRack host global options.
/// Host global options intentionally never claim single-letter short aliases to avoid colliding with plugin commands.
/// </summary>
public static class GlobalOptionNames
{
    /// <summary>Host output format option (<c>text</c> or <c>json</c>); may be shadowed locally by subcommands.</summary>
    public const string Output = "--output";

    /// <summary>Non-shadowed alias for host output format (<c>text</c> or <c>json</c>).</summary>
    public const string OutputFormat = "--output-format";

    /// <summary>Selects the active configuration profile for this invocation.</summary>
    public const string Profile = "--profile";

    /// <summary>Enables verbose diagnostic output on <c>stderr</c>.</summary>
    public const string Verbose = "--verbose";

    /// <summary>Disables plugin index discovery and plugin runtime loading for this invocation.</summary>
    public const string NoPlugin = "--no-plugin";
}
