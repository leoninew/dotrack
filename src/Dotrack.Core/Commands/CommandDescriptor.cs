using Dotrack.Abstractions.Commands;

namespace Dotrack.Core.Commands;

/// <summary>
/// Immutable descriptor representing a validated node in the Dotrack command tree.
/// </summary>
public sealed class CommandDescriptor
{
    internal CommandDescriptor(
        string name,
        string fullPath,
        IReadOnlyList<string> aliases,
        string? description,
        bool allowUnmatchedTokens,
        bool hidden,
        bool isPlaceholder,
        string? pluginId,
        Type? commandType,
        Type? parentCommandType,
        Func<ICommandContext, CancellationToken, Task<int>>? handler,
        bool hasExecutionBody,
        IReadOnlyList<OptionDescriptor> options,
        IReadOnlyList<ArgumentDescriptor> arguments,
        IReadOnlyList<CommandDescriptor> subCommands)
    {
        Name = name;
        FullPath = fullPath;
        Aliases = aliases;
        Description = description;
        AllowUnmatchedTokens = allowUnmatchedTokens;
        Hidden = hidden;
        IsPlaceholder = isPlaceholder;
        PluginId = pluginId;
        CommandType = commandType;
        ParentCommandType = parentCommandType;
        Handler = handler;
        HasExecutionBody = hasExecutionBody;
        Options = options;
        Arguments = arguments;
        SubCommands = subCommands;
    }

    /// <summary>Gets the primary command name.</summary>
    public string Name { get; }

    /// <summary>Gets the space-delimited full command path (for example, <c>"config set"</c>).</summary>
    public string FullPath { get; }

    /// <summary>Gets alternative command aliases.</summary>
    public IReadOnlyList<string> Aliases { get; }

    /// <summary>Gets the help description for this command.</summary>
    public string? Description { get; }

    /// <summary>Gets a value indicating whether unmatched trailing tokens are forwarded to <see cref="ICommandContext.UnmatchedTokens"/>.</summary>
    public bool AllowUnmatchedTokens { get; }

    /// <summary>Gets a value indicating whether this command is hidden from help listings.</summary>
    public bool Hidden { get; }

    /// <summary>Gets a value indicating whether this node is a Stage 1 lazy-loading placeholder.</summary>
    public bool IsPlaceholder { get; }

    /// <summary>Gets the owning plugin identifier when this command is associated with a plugin.</summary>
    public string? PluginId { get; }

    /// <summary>Gets the declarative command CLR type, or <see langword="null"/> for programmatic or placeholder commands.</summary>
    public Type? CommandType { get; }

    /// <summary>Gets the declared parent command CLR type, if any.</summary>
    public Type? ParentCommandType { get; }

    /// <summary>Gets the programmatic execution handler delegate, if any.</summary>
    public Func<ICommandContext, CancellationToken, Task<int>>? Handler { get; }

    /// <summary>
    /// Gets a value indicating whether this command has its own execution logic
    /// (as opposed to a group-only parent command that renders help by default).
    /// </summary>
    public bool HasExecutionBody { get; }

    /// <summary>Gets the options defined directly on this command.</summary>
    public IReadOnlyList<OptionDescriptor> Options { get; }

    /// <summary>Gets the positional arguments defined on this command, ordered ascending by <see cref="ArgumentDescriptor.Order"/>.</summary>
    public IReadOnlyList<ArgumentDescriptor> Arguments { get; }

    /// <summary>Gets the direct subcommands of this command.</summary>
    public IReadOnlyList<CommandDescriptor> SubCommands { get; }
}
