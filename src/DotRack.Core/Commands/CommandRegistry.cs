using System.Reflection;
using DotRack.Abstractions.Commands;
using DotRack.Core.Parsing;

namespace DotRack.Core.Commands;

/// <summary>
/// Collects declarative, programmatic, and placeholder command definitions and builds a validated command tree.
/// Detects duplicate command names/aliases, case-sensitive option alias conflicts, invalid parent cycles,
/// and positional argument ordering violations during registration.
/// </summary>
public sealed class CommandRegistry
{
    private readonly List<Type> _declarativeTypes = [];
    private readonly HashSet<Type> _declarativeTypeSet = [];
    private readonly List<CommandBuilder> _programmaticRoots = [];
    private readonly List<PlaceholderSpec> _placeholders = [];

    /// <summary>
    /// Registers a declarative command class decorated with <see cref="CommandAttribute"/>.
    /// </summary>
    /// <typeparam name="TCommand">The command class implementing <see cref="ICommand"/>.</typeparam>
    /// <returns>The current registry instance.</returns>
    public CommandRegistry AddCommand<TCommand>()
        where TCommand : class, ICommand
    {
        return AddCommand(typeof(TCommand));
    }

    /// <summary>
    /// Registers a declarative command class decorated with <see cref="CommandAttribute"/>.
    /// </summary>
    /// <param name="commandType">The command CLR type implementing <see cref="ICommand"/>.</param>
    /// <returns>The current registry instance.</returns>
    public CommandRegistry AddCommand(Type commandType)
    {
        ArgumentNullException.ThrowIfNull(commandType);
        ValidateDeclarativeCommandType(commandType);

        if (_declarativeTypeSet.Add(commandType))
        {
            _declarativeTypes.Add(commandType);
        }

        return this;
    }

    /// <summary>
    /// Scans an assembly and registers all public non-abstract classes implementing <see cref="ICommand"/>
    /// and decorated with <see cref="CommandAttribute"/>.
    /// </summary>
    /// <param name="assembly">The assembly to scan.</param>
    /// <returns>The current registry instance.</returns>
    public CommandRegistry AddCommandsFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var commandTypes = assembly
            .GetExportedTypes()
            .Where(static t =>
                t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false } &&
                typeof(ICommand).IsAssignableFrom(t) &&
                t.GetCustomAttribute<CommandAttribute>(inherit: false) is not null)
            .OrderBy(static t => t.FullName, StringComparer.Ordinal);

        foreach (var type in commandTypes)
        {
            AddCommand(type);
        }

        return this;
    }

    /// <summary>
    /// Registers a programmatic top-level command using <see cref="ICommandBuilder"/>.
    /// </summary>
    /// <param name="name">The primary command name.</param>
    /// <param name="configure">Configuration callback.</param>
    /// <returns>The current registry instance.</returns>
    public CommandRegistry AddCommand(string name, Action<ICommandBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var builder = new CommandBuilder(name);
        configure(builder);
        _programmaticRoots.Add(builder);
        return this;
    }

    /// <summary>
    /// Registers a lightweight Stage 1 top-level placeholder command (used by lazy-loading plugin indexes).
    /// </summary>
    /// <param name="name">The top-level command name.</param>
    /// <param name="description">Optional help description from the plugin manifest.</param>
    /// <param name="aliases">Optional command aliases.</param>
    /// <param name="pluginId">Optional owning plugin identifier.</param>
    /// <returns>The current registry instance.</returns>
    public CommandRegistry AddPlaceholderCommand(
        string name,
        string? description = null,
        IReadOnlyList<string>? aliases = null,
        string? pluginId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var normalizedAliases = NormalizeAliases(aliases ?? [], name.Trim());
        _placeholders.Add(new PlaceholderSpec(name.Trim(), description, normalizedAliases, pluginId));
        return this;
    }

    /// <summary>
    /// Removes a previously registered placeholder command by its primary name (used before Stage 2 activation).
    /// </summary>
    /// <param name="name">The placeholder command name to remove.</param>
    /// <returns><see langword="true"/> if a placeholder was removed; otherwise, <see langword="false"/>.</returns>
    public bool RemovePlaceholderCommand(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _placeholders.RemoveAll(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
    }

    /// <summary>
    /// Validates all registered definitions and builds an immutable hierarchy of <see cref="CommandDescriptor"/> roots.
    /// </summary>
    /// <returns>The validated top-level command descriptors.</returns>
    public IReadOnlyList<CommandDescriptor> Build()
    {
        var declarativeNodes = new Dictionary<Type, MutableNode>();

        // 1. Inspect every declarative command type
        foreach (var type in _declarativeTypes)
        {
            var node = CreateDeclarativeNode(type);
            declarativeNodes[type] = node;
        }

        // 2. Link declarative parent-child hierarchy & detect missing parents or cycles
        var declarativeRoots = new List<MutableNode>();
        foreach (var (type, node) in declarativeNodes)
        {
            if (node.ParentCommandType is null)
            {
                declarativeRoots.Add(node);
                continue;
            }

            if (node.ParentCommandType == type)
            {
                throw new CommandRegistrationException(
                    $"Command '{node.Name}' ({type.FullName}) cannot declare itself as its own parent.",
                    node.Name,
                    node.Name);
            }

            if (!declarativeNodes.TryGetValue(node.ParentCommandType, out var parentNode))
            {
                throw new CommandRegistrationException(
                    $"Parent command type '{node.ParentCommandType.FullName}' referenced by command '{node.Name}' ({type.FullName}) is not registered.",
                    node.Name,
                    node.ParentCommandType.Name);
            }

            parentNode.Children.Add(node);
        }

        DetectParentCycles(declarativeNodes);

        // 3. Build programmatic trees
        var allRoots = new List<MutableNode>(declarativeRoots.Count + _programmaticRoots.Count + _placeholders.Count);
        allRoots.AddRange(declarativeRoots);

        foreach (var builder in _programmaticRoots)
        {
            allRoots.Add(CreateProgrammaticNode(builder));
        }

        // 4. Add Stage 1 placeholders
        foreach (var placeholder in _placeholders)
        {
            allRoots.Add(new MutableNode(
                placeholder.Name,
                placeholder.Aliases,
                placeholder.Description,
                allowUnmatchedTokens: true,
                hidden: false,
                isPlaceholder: true,
                placeholder.PluginId,
                commandType: null,
                parentCommandType: null,
                handler: null,
                hasExecutionBody: false,
                options: [],
                arguments: []));
        }

        // 5. Validate sibling conflicts recursively and materialize immutable descriptors
        return FinalizeLevel(allRoots, parentPath: null);
    }

    private static void ValidateDeclarativeCommandType(Type commandType)
    {
        if (!commandType.IsClass || commandType.IsAbstract || commandType.IsGenericTypeDefinition)
        {
            throw new CommandRegistrationException(
                $"Command type '{commandType.FullName}' must be a non-abstract, non-generic-definition class.",
                commandType.Name);
        }

        if (!typeof(ICommand).IsAssignableFrom(commandType))
        {
            throw new CommandRegistrationException(
                $"Command type '{commandType.FullName}' must implement '{nameof(ICommand)}'.",
                commandType.Name);
        }

        if (commandType.GetCustomAttribute<CommandAttribute>(inherit: false) is null)
        {
            throw new CommandRegistrationException(
                $"Command type '{commandType.FullName}' must be decorated with [{nameof(CommandAttribute)}].",
                commandType.Name);
        }
    }

    private static MutableNode CreateDeclarativeNode(Type commandType)
    {
        var commandAttr = commandType.GetCustomAttribute<CommandAttribute>(inherit: false)!;
        var parentType = ResolveParentCommandType(commandType, commandAttr.Name);
        var aliases = NormalizeAliases(commandAttr.Aliases, commandAttr.Name);

        var options = new List<OptionDescriptor>();
        var arguments = new List<ArgumentDescriptor>();

        var properties = commandType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var property in properties)
        {
            var optionAttr = property.GetCustomAttribute<OptionAttribute>(inherit: true);
            var argumentAttr = property.GetCustomAttribute<ArgumentAttribute>(inherit: true);

            if (optionAttr is not null && argumentAttr is not null)
            {
                throw new CommandRegistrationException(
                    $"Property '{property.Name}' on command '{commandAttr.Name}' cannot declare both [{nameof(OptionAttribute)}] and [{nameof(ArgumentAttribute)}].",
                    commandAttr.Name,
                    property.Name);
            }

            if (optionAttr is not null)
            {
                options.Add(BuildDeclarativeOption(commandAttr.Name, property, optionAttr));
            }
            else if (argumentAttr is not null)
            {
                arguments.Add(BuildDeclarativeArgument(commandAttr.Name, property, argumentAttr));
            }
        }

        ValidateOptions(commandAttr.Name, options);
        var orderedArguments = ValidateAndSortArguments(commandAttr.Name, arguments);
        var hasExecutionBody = DetermineHasExecutionBody(commandType);

        return new MutableNode(
            commandAttr.Name,
            aliases,
            commandAttr.Description,
            commandAttr.AllowUnmatchedTokens,
            commandAttr.Hidden,
            isPlaceholder: false,
            pluginId: null,
            commandType,
            parentType,
            handler: null,
            hasExecutionBody,
            options,
            orderedArguments);
    }

    private static MutableNode CreateProgrammaticNode(CommandBuilder builder)
    {
        var aliases = NormalizeAliases(builder.Aliases, builder.Name);
        var options = new List<OptionDescriptor>(builder.Options.Count);
        var arguments = new List<ArgumentDescriptor>(builder.Arguments.Count);

        foreach (var optSpec in builder.Options)
        {
            OptionAttribute parsed;
            try
            {
                parsed = new OptionAttribute(optSpec.Template);
            }
            catch (ArgumentException ex)
            {
                throw new CommandRegistrationException(
                    $"Invalid option template '{optSpec.Template}' on command '{builder.Name}': {ex.Message}",
                    builder.Name,
                    optSpec.Template);
            }

            options.Add(CreateOptionDescriptor(
                builder.Name,
                parsed.GetNames(),
                optSpec.ValueType,
                optSpec.Description,
                optSpec.Required,
                valueName: null,
                hidden: false,
                optSpec.HasDefaultValue,
                optSpec.DefaultValue,
                property: null));
        }

        foreach (var argSpec in builder.Arguments)
        {
            if (argSpec.Order < 0)
            {
                throw new CommandRegistrationException(
                    $"Positional argument '{argSpec.Name}' on command '{builder.Name}' has negative order {argSpec.Order}.",
                    builder.Name,
                    argSpec.Name);
            }

            arguments.Add(CreateArgumentDescriptor(
                builder.Name,
                argSpec.Order,
                argSpec.Name,
                argSpec.ValueType,
                argSpec.Description,
                argSpec.Required,
                argSpec.HasDefaultValue,
                argSpec.DefaultValue,
                property: null));
        }

        ValidateOptions(builder.Name, options);
        var orderedArguments = ValidateAndSortArguments(builder.Name, arguments);

        var node = new MutableNode(
            builder.Name,
            aliases,
            builder.Description,
            builder.AllowUnmatchedTokens,
            builder.Hidden,
            isPlaceholder: false,
            pluginId: null,
            commandType: null,
            parentCommandType: null,
            builder.Handler,
            hasExecutionBody: builder.Handler is not null,
            options,
            orderedArguments);

        foreach (var subBuilder in builder.ProgrammaticSubCommands)
        {
            node.Children.Add(CreateProgrammaticNode(subBuilder));
        }

        foreach (var declarativeSubType in builder.DeclarativeSubCommandTypes)
        {
            ValidateDeclarativeCommandType(declarativeSubType);
            node.Children.Add(CreateDeclarativeNode(declarativeSubType));
        }

        return node;
    }

    private static Type? ResolveParentCommandType(Type commandType, string commandName)
    {
        Type? genericParent = null;
        var current = commandType.BaseType;
        while (current is not null && current != typeof(object))
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(CommandBase<>))
            {
                genericParent = current.GetGenericArguments()[0];
                break;
            }

            current = current.BaseType;
        }

        var parentAttr = commandType.GetCustomAttribute<ParentCommandAttribute>(inherit: false);
        if (genericParent is not null && parentAttr is not null && genericParent != parentAttr.ParentCommandType)
        {
            throw new CommandRegistrationException(
                $"Command '{commandName}' ({commandType.FullName}) declares conflicting parents via CommandBase<{genericParent.Name}> and [ParentCommand(typeof({parentAttr.ParentCommandType.Name}))].",
                commandName);
        }

        return genericParent ?? parentAttr?.ParentCommandType;
    }

    private static bool DetermineHasExecutionBody(Type commandType)
    {
        var executeMethod = commandType.GetMethod(
            nameof(ICommand.ExecuteAsync),
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: [typeof(ICommandContext), typeof(CancellationToken)],
            modifiers: null);

        return executeMethod is not null && executeMethod.DeclaringType != typeof(CommandBase);
    }

    private static OptionDescriptor BuildDeclarativeOption(
        string commandName,
        PropertyInfo property,
        OptionAttribute attr)
    {
        if (!property.CanWrite)
        {
            throw new CommandRegistrationException(
                $"Option property '{property.Name}' on command '{commandName}' must have a setter.",
                commandName,
                property.Name);
        }

        var names = attr.GetNames();
        if (names.Count == 0)
        {
            throw new CommandRegistrationException(
                $"Option property '{property.Name}' on command '{commandName}' must declare a name or template.",
                commandName,
                property.Name);
        }

        return CreateOptionDescriptor(
            commandName,
            names,
            property.PropertyType,
            attr.Description,
            attr.Required,
            attr.ValueName,
            attr.Hidden,
            hasDefaultValue: false,
            defaultValue: null,
            property);
    }

    private static OptionDescriptor CreateOptionDescriptor(
        string commandName,
        IReadOnlyList<string> names,
        Type valueType,
        string? description,
        bool required,
        string? valueName,
        bool hidden,
        bool hasDefaultValue,
        object? defaultValue,
        PropertyInfo? property)
    {
        if (names.Count == 0)
        {
            throw new CommandRegistrationException(
                $"Option on command '{commandName}' must specify at least one name.",
                commandName);
        }

        if (!ValueConverter.IsSupportedType(valueType))
        {
            throw new CommandRegistrationException(
                $"Option '{names[0]}' on command '{commandName}' uses unsupported type '{valueType.FullName}'.",
                commandName,
                names[0]);
        }

        var isCollection = ValueConverter.IsCollectionType(valueType, out var elementType);
        var underlying = Nullable.GetUnderlyingType(valueType) ?? valueType;
        var isSwitch = !isCollection && underlying == typeof(bool);

        var primaryName = names[0];
        var aliases = names.Count > 1 ? names.Skip(1).ToArray() : [];

        return new OptionDescriptor(
            primaryName,
            aliases,
            names,
            valueType,
            isCollection,
            elementType,
            isSwitch,
            description,
            required,
            valueName,
            hidden,
            hasDefaultValue,
            defaultValue,
            property);
    }

    private static ArgumentDescriptor BuildDeclarativeArgument(
        string commandName,
        PropertyInfo property,
        ArgumentAttribute attr)
    {
        if (!property.CanWrite)
        {
            throw new CommandRegistrationException(
                $"Argument property '{property.Name}' on command '{commandName}' must have a setter.",
                commandName,
                property.Name);
        }

        var argName = string.IsNullOrWhiteSpace(attr.Name) ? property.Name : attr.Name.Trim();

        return CreateArgumentDescriptor(
            commandName,
            attr.Order,
            argName,
            property.PropertyType,
            attr.Description,
            attr.Required,
            hasDefaultValue: false,
            defaultValue: null,
            property);
    }

    private static ArgumentDescriptor CreateArgumentDescriptor(
        string commandName,
        int order,
        string name,
        Type valueType,
        string? description,
        bool required,
        bool hasDefaultValue,
        object? defaultValue,
        PropertyInfo? property)
    {
        if (order < 0)
        {
            throw new CommandRegistrationException(
                $"Positional argument '{name}' on command '{commandName}' cannot have a negative order ({order}).",
                commandName,
                name);
        }

        if (!ValueConverter.IsSupportedType(valueType))
        {
            throw new CommandRegistrationException(
                $"Positional argument '{name}' on command '{commandName}' uses unsupported type '{valueType.FullName}'.",
                commandName,
                name);
        }

        var isCollection = ValueConverter.IsCollectionType(valueType, out var elementType);

        return new ArgumentDescriptor(
            order,
            name,
            valueType,
            isCollection,
            elementType,
            description,
            required,
            hasDefaultValue,
            defaultValue,
            property);
    }

    private static void ValidateOptions(string commandName, List<OptionDescriptor> options)
    {
        // Option aliases are strictly case-sensitive (-O and -o are distinct).
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in options)
        {
            foreach (var token in option.AllNames)
            {
                if (!seenTokens.Add(token))
                {
                    throw new CommandRegistrationException(
                        $"Duplicate option token '{token}' detected on command '{commandName}'.",
                        commandName,
                        token);
                }
            }
        }
    }

    private static ArgumentDescriptor[] ValidateAndSortArguments(
        string commandName,
        List<ArgumentDescriptor> arguments)
    {
        if (arguments.Count == 0)
        {
            return [];
        }

        var seenOrders = new HashSet<int>();
        foreach (var arg in arguments)
        {
            if (!seenOrders.Add(arg.Order))
            {
                throw new CommandRegistrationException(
                    $"Duplicate positional argument Order={arg.Order} detected on command '{commandName}' (argument '{arg.Name}').",
                    commandName,
                    arg.Name);
            }
        }

        var ordered = arguments.OrderBy(static a => a.Order).ToArray();
        var maxOrder = ordered[^1].Order;

        foreach (var arg in ordered)
        {
            if (arg.IsCollection && arg.Order != maxOrder)
            {
                throw new CommandRegistrationException(
                    $"Multi-value positional argument '{arg.Name}' (Order={arg.Order}) on command '{commandName}' must be the last argument (max Order={maxOrder}).",
                    commandName,
                    arg.Name);
            }
        }

        return ordered;
    }

    private static void DetectParentCycles(Dictionary<Type, MutableNode> nodes)
    {
        var visiting = new HashSet<Type>();
        var visited = new HashSet<Type>();

        foreach (var type in nodes.Keys)
        {
            if (visited.Contains(type))
            {
                continue;
            }

            visiting.Clear();
            var current = type;
            while (current is not null)
            {
                if (visited.Contains(current))
                {
                    break;
                }

                if (!visiting.Add(current))
                {
                    var nodeName = nodes[current].Name;
                    throw new CommandRegistrationException(
                        $"Circular parent command hierarchy detected involving '{nodeName}' ({current.FullName}).",
                        nodeName,
                        nodeName);
                }

                current = nodes.TryGetValue(current, out var currentNode)
                    ? currentNode.ParentCommandType
                    : null;
            }

            foreach (var seen in visiting)
            {
                visited.Add(seen);
            }
        }
    }

    private static CommandDescriptor[] FinalizeLevel(List<MutableNode> siblings, string? parentPath)
    {
        var seenCommandTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<CommandDescriptor>(siblings.Count);

        foreach (var node in siblings)
        {
            var fullPath = string.IsNullOrEmpty(parentPath)
                ? node.Name
                : $"{parentPath} {node.Name}";

            if (!seenCommandTokens.Add(node.Name))
            {
                throw new CommandRegistrationException(
                    $"Duplicate command name '{node.Name}' at level '{parentPath ?? "<root>"}'.",
                    fullPath,
                    node.Name);
            }

            foreach (var alias in node.Aliases)
            {
                if (!seenCommandTokens.Add(alias))
                {
                    throw new CommandRegistrationException(
                        $"Command alias '{alias}' on command '{fullPath}' conflicts with an existing command name or alias at level '{parentPath ?? "<root>"}'.",
                        fullPath,
                        alias);
                }
            }

            var finalizedChildren = FinalizeLevel(node.Children, fullPath);

            result.Add(new CommandDescriptor(
                node.Name,
                fullPath,
                node.Aliases,
                node.Description,
                node.AllowUnmatchedTokens,
                node.Hidden,
                node.IsPlaceholder,
                node.PluginId,
                node.CommandType,
                node.ParentCommandType,
                node.Handler,
                node.HasExecutionBody,
                node.Options,
                node.Arguments,
                finalizedChildren));
        }

        return result.ToArray();
    }

    private static string[] NormalizeAliases(IEnumerable<string> rawAliases, string primaryName)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primaryName };

        foreach (var raw in rawAliases)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (seen.Add(trimmed))
            {
                list.Add(trimmed);
            }
        }

        return list.ToArray();
    }

    private sealed record PlaceholderSpec(
        string Name,
        string? Description,
        IReadOnlyList<string> Aliases,
        string? PluginId);

    private sealed class MutableNode(
        string name,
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
        IReadOnlyList<ArgumentDescriptor> arguments)
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Aliases { get; } = aliases;

        public string? Description { get; } = description;

        public bool AllowUnmatchedTokens { get; } = allowUnmatchedTokens;

        public bool Hidden { get; } = hidden;

        public bool IsPlaceholder { get; } = isPlaceholder;

        public string? PluginId { get; } = pluginId;

        public Type? CommandType { get; } = commandType;

        public Type? ParentCommandType { get; } = parentCommandType;

        public Func<ICommandContext, CancellationToken, Task<int>>? Handler { get; } = handler;

        public bool HasExecutionBody { get; } = hasExecutionBody;

        public IReadOnlyList<OptionDescriptor> Options { get; } = options;

        public IReadOnlyList<ArgumentDescriptor> Arguments { get; } = arguments;

        public List<MutableNode> Children { get; } = [];
    }
}
