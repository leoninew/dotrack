namespace DotRack.Abstractions.Commands;

/// <summary>
/// Declares a CLI command class and its routing metadata.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class CommandAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CommandAttribute"/> class.
    /// </summary>
    /// <param name="name">The primary command name.</param>
    public CommandAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    /// <summary>
    /// Gets the primary command name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets or sets alternative names that resolve to this command.
    /// </summary>
    public string[] Aliases { get; set; } = [];

    /// <summary>
    /// Gets or sets a concise description shown in command help output.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether unmatched trailing tokens are passed through
    /// to <see cref="ICommandContext.UnmatchedTokens"/> instead of triggering a parse error.
    /// </summary>
    public bool AllowUnmatchedTokens { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the command is hidden from help listings.
    /// </summary>
    public bool Hidden { get; set; }
}
