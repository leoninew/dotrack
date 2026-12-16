using DotRack.Abstractions.Output;

namespace DotRack.Core.Parsing;

/// <summary>
/// Captures host bootstrap switches extracted during Stage 0 early parsing before plugin discovery or command tree construction.
/// </summary>
public sealed record Stage0ParseResult
{
    /// <summary>Gets a value indicating whether plugin loading is disabled (via CLI or environment variable).</summary>
    public bool NoPlugin { get; init; }

    /// <summary>Gets a value indicating whether <c>--no-plugin</c> was explicitly supplied on the command line.</summary>
    public bool HasCliNoPlugin { get; init; }

    /// <summary>Gets the resolved profile name from CLI or environment variable, if specified.</summary>
    public string? Profile { get; init; }

    /// <summary>Gets a value indicating whether <c>--profile</c> was explicitly supplied on the command line.</summary>
    public bool HasCliProfile { get; init; }

    /// <summary>Gets the resolved output format from CLI or environment variable, if specified and valid.</summary>
    public OutputFormat? OutputFormat { get; init; }

    /// <summary>Gets a value indicating whether an output format option was explicitly supplied on the command line.</summary>
    public bool HasCliOutputFormat { get; init; }

    /// <summary>Gets a value indicating whether verbose diagnostics are enabled (via CLI or environment variable).</summary>
    public bool IsVerbose { get; init; }

    /// <summary>Gets a value indicating whether <c>--verbose</c> was explicitly supplied on the command line.</summary>
    public bool HasCliVerbose { get; init; }

    /// <summary>Gets the first non-option command token before <c>--</c>, if any.</summary>
    public string? FirstCommandToken { get; init; }

    /// <summary>Gets a value indicating whether a help token (<c>-h</c>, <c>-?</c>, <c>--help</c>) appeared before <c>--</c>.</summary>
    public bool IsHelpRequested { get; init; }

    /// <summary>Gets a value indicating whether <c>--version</c> appeared before <c>--</c>.</summary>
    public bool IsVersionRequested { get; init; }
}
