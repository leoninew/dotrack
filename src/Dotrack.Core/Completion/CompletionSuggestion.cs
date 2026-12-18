namespace Dotrack.Core.Completion;

/// <summary>
/// Pure Dotrack representation of a single shell auto-completion candidate (never leaks <c>System.CommandLine</c> types).
/// </summary>
/// <param name="Label">The candidate token text to insert.</param>
/// <param name="Description">Optional human-readable help description.</param>
/// <param name="Kind">Optional candidate kind (for example, <c>"Keyword"</c> or <c>"Value"</c>).</param>
public sealed record CompletionSuggestion(
    string Label,
    string? Description = null,
    string? Kind = null);
