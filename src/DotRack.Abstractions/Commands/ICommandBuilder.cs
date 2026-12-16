namespace DotRack.Abstractions.Commands;

/// <summary>
/// Fluent builder for programmatically defining a command, its options, arguments, handler, and subcommands
/// without exposing any underlying command-line parser library types.
/// </summary>
public interface ICommandBuilder
{
    /// <summary>
    /// Gets the primary name of the command being configured.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Sets the help description for this command.
    /// </summary>
    /// <param name="description">The description text.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder WithDescription(string description);

    /// <summary>
    /// Adds one or more aliases for this command.
    /// </summary>
    /// <param name="aliases">The alias names.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder WithAliases(params string[] aliases);

    /// <summary>
    /// Configures whether unmatched trailing tokens are forwarded to <see cref="ICommandContext.UnmatchedTokens"/>.
    /// </summary>
    /// <param name="allow"><see langword="true"/> to allow unmatched tokens; otherwise, <see langword="false"/>.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder WithAllowUnmatchedTokens(bool allow = true);

    /// <summary>
    /// Configures whether this command is hidden from help listings.
    /// </summary>
    /// <param name="hidden"><see langword="true"/> to hide the command; otherwise, <see langword="false"/>.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder WithHidden(bool hidden = true);

    /// <summary>
    /// Registers the asynchronous execution handler for this command.
    /// </summary>
    /// <param name="handler">The execution delegate returning a process exit code.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder WithHandler(Func<ICommandContext, CancellationToken, Task<int>> handler);

    /// <summary>
    /// Adds a typed option to this command.
    /// </summary>
    /// <param name="template">The option name or pipe-delimited template (for example, <c>"-k|--key"</c>).</param>
    /// <param name="valueType">The CLR type to parse option values into.</param>
    /// <param name="description">Optional help description.</param>
    /// <param name="required">Whether the option is required.</param>
    /// <param name="defaultValue">Optional default value when the option is omitted.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddOption(
        string template,
        Type valueType,
        string? description = null,
        bool required = false,
        object? defaultValue = null);

    /// <summary>
    /// Adds a strongly typed option to this command.
    /// </summary>
    /// <typeparam name="TValue">The CLR type to parse option values into.</typeparam>
    /// <param name="template">The option name or pipe-delimited template (for example, <c>"-k|--key"</c>).</param>
    /// <param name="description">Optional help description.</param>
    /// <param name="required">Whether the option is required.</param>
    /// <param name="defaultValue">Optional default value when the option is omitted.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddOption<TValue>(
        string template,
        string? description = null,
        bool required = false,
        TValue? defaultValue = default);

    /// <summary>
    /// Adds a typed positional argument with an explicit zero-based order.
    /// </summary>
    /// <param name="order">The zero-based positional order.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="valueType">The CLR type to parse argument values into.</param>
    /// <param name="description">Optional help description.</param>
    /// <param name="required">Whether the argument is required.</param>
    /// <param name="defaultValue">Optional default value when omitted.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddArgument(
        int order,
        string name,
        Type valueType,
        string? description = null,
        bool required = false,
        object? defaultValue = null);

    /// <summary>
    /// Adds a strongly typed positional argument with an explicit zero-based order.
    /// </summary>
    /// <typeparam name="TValue">The CLR type to parse argument values into.</typeparam>
    /// <param name="order">The zero-based positional order.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="description">Optional help description.</param>
    /// <param name="required">Whether the argument is required.</param>
    /// <param name="defaultValue">Optional default value when omitted.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddArgument<TValue>(
        int order,
        string name,
        string? description = null,
        bool required = false,
        TValue? defaultValue = default);

    /// <summary>
    /// Adds a programmatic subcommand under this command.
    /// </summary>
    /// <param name="name">The subcommand name.</param>
    /// <param name="configure">An action that configures the subcommand.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddSubCommand(string name, Action<ICommandBuilder> configure);

    /// <summary>
    /// Adds a declarative subcommand type under this command.
    /// </summary>
    /// <typeparam name="TCommand">The declarative subcommand type.</typeparam>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddSubCommand<TCommand>()
        where TCommand : class, ICommand;

    /// <summary>
    /// Adds a declarative subcommand type under this command.
    /// </summary>
    /// <param name="commandType">The declarative subcommand type implementing <see cref="ICommand"/>.</param>
    /// <returns>The current builder instance.</returns>
    ICommandBuilder AddSubCommand(Type commandType);
}
