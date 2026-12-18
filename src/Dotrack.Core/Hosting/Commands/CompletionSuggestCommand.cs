using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Core.Completion;

namespace Dotrack.Core.Hosting.Commands;

/// <summary>
/// Hidden <c>completion suggest</c> subcommand returning dynamic completion candidates without loading plugin ALCs.
/// </summary>
[Command("suggest", Description = "Compute dynamic shell completion candidates.", Hidden = true)]
public sealed class CompletionSuggestCommand(CompletionEngine engine) : CommandBase<CompletionCommand>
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
        return WriteSuggestions(engine, context, Line, Position);
    }

    internal static Task<int> WriteSuggestions(
        CompletionEngine engine,
        ICommandContext context,
        string line,
        int? position)
    {
        var suggestions = engine.Suggest(line, position, context.Host.CommandName);
        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Line = line,
                Position = position ?? line.Length,
                Count = suggestions.Count,
                Suggestions = suggestions,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var suggestion in suggestions)
        {
            context.Output.WriteResultLine(suggestion.Label);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}
