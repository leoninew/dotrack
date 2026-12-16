using DotRack.Core.Commands;
using DotRack.Core.Execution;

namespace DotRack.Core.Completion;

/// <summary>
/// Dynamic command-line completion engine backed internally by <c>System.CommandLine</c> 2.0
/// <c>ParseResult.GetCompletions()</c> while exposing only pure DotRack types.
/// Operates solely over registered descriptors (including Stage 1 plugin placeholders) without loading any plugin ALC.
/// </summary>
public sealed class CompletionEngine(
    CommandRegistry registry,
    bool includeHostGlobalOptions = true,
    bool enableRootVersionOption = true)
{
    private readonly CommandRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    /// <summary>
    /// Computes shell completion candidates for <paramref name="commandLine"/> at <paramref name="position"/>.
    /// </summary>
    public IReadOnlyList<CompletionSuggestion> Suggest(
        string? commandLine,
        int? position = null,
        string? commandName = null)
    {
        var raw = commandLine ?? string.Empty;
        var cursor = Math.Clamp(position ?? raw.Length, 0, raw.Length);
        var (normalizedLine, adjustedCursor) = StripLeadingCommandToken(raw, cursor, commandName);

        var adapted = SystemCommandLineAdapter.Build(
            _registry.Build(),
            rootDescription: commandName ?? "dotrack",
            includeHostGlobalOptions: includeHostGlobalOptions,
            enableRootVersionOption: enableRootVersionOption);

        var parseResult = adapted.RootCommand.Parse(normalizedLine);
        var items = parseResult.GetCompletions(adjustedCursor);

        var results = new List<CompletionSuggestion>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Label) || !seen.Add(item.Label))
            {
                continue;
            }

            results.Add(new CompletionSuggestion(item.Label, item.Documentation, item.Kind));
        }

        // If the cursor is immediately at the end of a non-whitespace token (for example, "acme gr" where "gr"
        // is an exact alias of "greet"), also offer sibling command/alias names sharing that prefix so Tab expands "gr" -> "greet".
        if (adjustedCursor > 0 &&
            adjustedCursor <= normalizedLine.Length &&
            !char.IsWhiteSpace(normalizedLine[adjustedCursor - 1]))
        {
            var tokenStart = adjustedCursor;
            while (tokenStart > 0 && !char.IsWhiteSpace(normalizedLine[tokenStart - 1]))
            {
                tokenStart--;
            }

            var currentWord = normalizedLine[tokenStart..adjustedCursor];
            if (!currentWord.StartsWith('-'))
            {
                var beforeWord = normalizedLine[..tokenStart];
                var parentParse = adapted.RootCommand.Parse(beforeWord);
                foreach (var sibling in parentParse.GetCompletions(beforeWord.Length))
                {
                    if (!string.IsNullOrWhiteSpace(sibling.Label) &&
                        !sibling.Label.StartsWith('-') &&
                        sibling.Label.StartsWith(currentWord, StringComparison.OrdinalIgnoreCase) &&
                        seen.Add(sibling.Label))
                    {
                        results.Add(new CompletionSuggestion(sibling.Label, sibling.Documentation, sibling.Kind));
                    }
                }
            }
        }

        return results;
    }

    private static (string NormalizedLine, int AdjustedCursor) StripLeadingCommandToken(
        string raw,
        int cursor,
        string? commandName)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(commandName))
        {
            return (raw, cursor);
        }

        var trimmedStart = 0;
        while (trimmedStart < raw.Length && char.IsWhiteSpace(raw[trimmedStart]))
        {
            trimmedStart++;
        }

        var tokenEnd = trimmedStart;
        while (tokenEnd < raw.Length && !char.IsWhiteSpace(raw[tokenEnd]))
        {
            tokenEnd++;
        }

        var firstToken = raw[trimmedStart..tokenEnd].Trim('"', '\'');
        var fileName = Path.GetFileName(firstToken);
        var cmd = commandName.Trim();

        var matchesExecutable =
            string.Equals(fileName, cmd, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, $"{cmd}.exe", StringComparison.OrdinalIgnoreCase);

        if (!matchesExecutable)
        {
            return (raw, cursor);
        }

        if (tokenEnd >= raw.Length)
        {
            return (string.Empty, 0);
        }

        // Skip single whitespace delimiter immediately following the executable token.
        var stripLength = tokenEnd + 1;
        var normalized = raw[stripLength..];
        var adjusted = Math.Max(0, cursor - stripLength);
        return (normalized, Math.Min(adjusted, normalized.Length));
    }
}
