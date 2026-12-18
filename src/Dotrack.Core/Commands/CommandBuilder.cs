using Dotrack.Abstractions.Commands;

namespace Dotrack.Core.Commands;

/// <summary>
/// Internal implementation of <see cref="ICommandBuilder"/> for fluent programmatic command registration.
/// </summary>
internal sealed class CommandBuilder : ICommandBuilder
{
    public CommandBuilder(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public string Name { get; }

    public string? Description { get; private set; }

    public List<string> Aliases { get; } = [];

    public bool AllowUnmatchedTokens { get; private set; }

    public bool Hidden { get; private set; }

    public Func<ICommandContext, CancellationToken, Task<int>>? Handler { get; private set; }

    public List<ProgrammaticOptionSpec> Options { get; } = [];

    public List<ProgrammaticArgumentSpec> Arguments { get; } = [];

    public List<CommandBuilder> ProgrammaticSubCommands { get; } = [];

    public List<Type> DeclarativeSubCommandTypes { get; } = [];

    public ICommandBuilder WithDescription(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        Description = description;
        return this;
    }

    public ICommandBuilder WithAliases(params string[] aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        foreach (var alias in aliases)
        {
            if (string.IsNullOrWhiteSpace(alias))
            {
                throw new CommandRegistrationException(
                    $"Command '{Name}' contains an empty alias.",
                    Name);
            }

            Aliases.Add(alias.Trim());
        }

        return this;
    }

    public ICommandBuilder WithAllowUnmatchedTokens(bool allow = true)
    {
        AllowUnmatchedTokens = allow;
        return this;
    }

    public ICommandBuilder WithHidden(bool hidden = true)
    {
        Hidden = hidden;
        return this;
    }

    public ICommandBuilder WithHandler(Func<ICommandContext, CancellationToken, Task<int>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Handler = handler;
        return this;
    }

    public ICommandBuilder AddOption(
        string template,
        Type valueType,
        string? description = null,
        bool required = false,
        object? defaultValue = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);
        ArgumentNullException.ThrowIfNull(valueType);

        Options.Add(new ProgrammaticOptionSpec(
            template,
            valueType,
            description,
            required,
            HasDefaultValue: defaultValue is not null,
            defaultValue));
        return this;
    }

    public ICommandBuilder AddOption<TValue>(
        string template,
        string? description = null,
        bool required = false,
        TValue? defaultValue = default)
    {
        var hasDefault = !EqualityComparer<TValue?>.Default.Equals(defaultValue, default);
        Options.Add(new ProgrammaticOptionSpec(
            template,
            typeof(TValue),
            description,
            required,
            hasDefault,
            defaultValue));
        return this;
    }

    public ICommandBuilder AddArgument(
        int order,
        string name,
        Type valueType,
        string? description = null,
        bool required = false,
        object? defaultValue = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(valueType);

        Arguments.Add(new ProgrammaticArgumentSpec(
            order,
            name.Trim(),
            valueType,
            description,
            required,
            HasDefaultValue: defaultValue is not null,
            defaultValue));
        return this;
    }

    public ICommandBuilder AddArgument<TValue>(
        int order,
        string name,
        string? description = null,
        bool required = false,
        TValue? defaultValue = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var hasDefault = !EqualityComparer<TValue?>.Default.Equals(defaultValue, default);
        Arguments.Add(new ProgrammaticArgumentSpec(
            order,
            name.Trim(),
            typeof(TValue),
            description,
            required,
            hasDefault,
            defaultValue));
        return this;
    }

    public ICommandBuilder AddSubCommand(string name, Action<ICommandBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var subBuilder = new CommandBuilder(name);
        configure(subBuilder);
        ProgrammaticSubCommands.Add(subBuilder);
        return this;
    }

    public ICommandBuilder AddSubCommand<TCommand>()
        where TCommand : class, ICommand
    {
        return AddSubCommand(typeof(TCommand));
    }

    public ICommandBuilder AddSubCommand(Type commandType)
    {
        ArgumentNullException.ThrowIfNull(commandType);
        DeclarativeSubCommandTypes.Add(commandType);
        return this;
    }
}

internal sealed record ProgrammaticOptionSpec(
    string Template,
    Type ValueType,
    string? Description,
    bool Required,
    bool HasDefaultValue,
    object? DefaultValue);

internal sealed record ProgrammaticArgumentSpec(
    int Order,
    string Name,
    Type ValueType,
    string? Description,
    bool Required,
    bool HasDefaultValue,
    object? DefaultValue);
