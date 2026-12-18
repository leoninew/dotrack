namespace Dotrack.Abstractions.Commands;

/// <summary>
/// Declares a command-line option bound to a command property.
/// Supports pipe-delimited templates (for example, <c>"-k|--key"</c> or <c>"-pv|--product-version"</c>)
/// as well as explicit <see cref="Name"/> and <see cref="Aliases"/> properties.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class OptionAttribute : Attribute
{
    private readonly string[] _templateTokens;

    /// <summary>
    /// Initializes a new instance of the <see cref="OptionAttribute"/> class for explicit name and alias configuration.
    /// </summary>
    public OptionAttribute()
    {
        _templateTokens = [];
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OptionAttribute"/> class from a pipe-delimited option template.
    /// </summary>
    /// <param name="template">A single option name or pipe-delimited template such as <c>"-k|--key"</c>.</param>
    public OptionAttribute(string template)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);

        var rawSegments = template.Split('|');
        var parsedTokens = new List<string>(rawSegments.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawSegment in rawSegments)
        {
            var token = rawSegment.Trim();
            if (token.Length == 0)
            {
                throw new ArgumentException(
                    $"Option template '{template}' contains an empty token.",
                    nameof(template));
            }

            if (seen.Add(token))
            {
                parsedTokens.Add(token);
            }
        }

        Template = template;
        _templateTokens = parsedTokens.ToArray();

        // Prefer the first long option ("--...") as canonical Name when present.
        var primary = parsedTokens.FirstOrDefault(static token => token.StartsWith("--", StringComparison.Ordinal))
            ?? parsedTokens[0];

        Name = primary;
        Aliases = parsedTokens
            .Where(token => !string.Equals(token, primary, StringComparison.Ordinal))
            .ToArray();
    }

    /// <summary>
    /// Gets the raw template passed to the constructor, if any.
    /// </summary>
    public string? Template { get; }

    /// <summary>
    /// Gets or sets the primary option name (for example, <c>"--key"</c>).
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets alternative option names or short flags (for example, <c>"-k"</c>, <c>"-pv"</c>).
    /// </summary>
    public string[] Aliases { get; set; } = [];

    /// <summary>
    /// Gets or sets a concise description shown in command help output.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the option must be supplied when invoking the command.
    /// </summary>
    public bool Required { get; set; }

    /// <summary>
    /// Gets or sets the display placeholder name for the option value in help output (for example, <c>"PATH"</c>).
    /// </summary>
    public string? ValueName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the option is hidden from help output.
    /// </summary>
    public bool Hidden { get; set; }

    /// <summary>
    /// Returns all distinct option names declared via <see cref="Name"/>, <see cref="Template"/>, and <see cref="Aliases"/>
    /// using case-sensitive (<see cref="StringComparer.Ordinal"/>) comparison.
    /// </summary>
    /// <returns>An ordered read-only list of distinct option tokens.</returns>
    public IReadOnlyList<string> GetNames()
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        AddToken(Name, result, seen);

        foreach (var token in _templateTokens)
        {
            AddToken(token, result, seen);
        }

        if (Aliases is not null)
        {
            foreach (var alias in Aliases)
            {
                AddToken(alias, result, seen);
            }
        }

        return result;
    }

    private static void AddToken(string? candidate, List<string> result, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return;
        }

        var trimmed = candidate.Trim();
        if (seen.Add(trimmed))
        {
            result.Add(trimmed);
        }
    }
}
