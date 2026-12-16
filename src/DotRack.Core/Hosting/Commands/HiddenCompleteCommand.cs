using DotRack.Abstractions.Commands;
using DotRack.Core.Completion;

namespace DotRack.Core.Hosting.Commands;

/// <summary>
/// Hidden top-level <c>__complete</c> callback invoked directly by PowerShell, Bash, and Zsh completion scripts.
/// </summary>
[Command("__complete", Description = "Internal shell completion callback.", Hidden = true)]
public sealed class HiddenCompleteCommand(CompletionEngine engine) : CommandBase
{
    /// <summary>Gets or sets the current command line buffer.</summary>
    [Option("--line", Description = "Current command line text to complete.")]
    public string Line { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional zero-based cursor offset within <see cref="Line"/>.</summary>
    [Option("--position", Description = "Zero-based cursor offset within --line.")]
    public int? Position { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return CompletionSuggestCommand.WriteSuggestions(engine, context, Line, Position);
    }
}
