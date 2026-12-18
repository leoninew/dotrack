using System.CommandLine;
using System.CommandLine.Completions;
using System.CommandLine.Help;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using Dotrack.Core.Commands;
using Dotrack.Core.Parsing;

namespace Dotrack.Core.Execution;

/// <summary>
/// Internal adapter translating pure <see cref="CommandDescriptor"/> trees into <see cref="System.CommandLine"/> symbols.
/// Keeps all <see cref="System.CommandLine"/> types strictly encapsulated inside <c>Dotrack.Core</c>.
/// </summary>
internal sealed class SystemCommandLineAdapter
{
    public static AdaptedCommandTree Build(
        IReadOnlyList<CommandDescriptor> rootDescriptors,
        string rootDescription,
        bool includeHostGlobalOptions,
        bool enableRootVersionOption)
    {
        var rootCommand = new RootCommand(rootDescription);

        // Replace built-in VersionOption so Dotrack controls unified text|json version output.
        for (var i = rootCommand.Options.Count - 1; i >= 0; i--)
        {
            if (rootCommand.Options[i] is VersionOption)
            {
                rootCommand.Options.RemoveAt(i);
            }
        }

        // Root without subcommand renders help when there are no parse errors (without clearing invalid option errors).
        rootCommand.Action = GroupHelpAction.Instance;

        GlobalOptionBindings? globalOptions = null;
        if (includeHostGlobalOptions)
        {
            // Host global options NEVER claim single-letter short aliases.
            var outputOption = new Option<string?>(GlobalOptionNames.Output)
            {
                Description = "Output format ('text' or 'json').",
                Recursive = true,
                AllowMultipleArgumentsPerToken = false,
            };
            AddStaticCompletions(outputOption, ["text", "json"]);

            var outputFormatOption = new Option<string?>(GlobalOptionNames.OutputFormat)
            {
                Description = "Output format ('text' or 'json'); unaffected if a subcommand shadows --output.",
                Recursive = true,
                AllowMultipleArgumentsPerToken = false,
            };
            AddStaticCompletions(outputFormatOption, ["text", "json"]);

            var profileOption = new Option<string?>(GlobalOptionNames.Profile)
            {
                Description = "Configuration profile name.",
                Recursive = true,
                AllowMultipleArgumentsPerToken = false,
            };

            var verboseOption = new Option<bool>(GlobalOptionNames.Verbose)
            {
                Description = "Enable verbose diagnostics on stderr.",
                Recursive = true,
            };

            var noPluginOption = new Option<bool>(GlobalOptionNames.NoPlugin)
            {
                Description = "Disable plugin discovery and loading for this invocation.",
                Recursive = true,
            };

            rootCommand.Options.Add(outputOption);
            rootCommand.Options.Add(outputFormatOption);
            rootCommand.Options.Add(profileOption);
            rootCommand.Options.Add(verboseOption);
            rootCommand.Options.Add(noPluginOption);

            globalOptions = new GlobalOptionBindings(
                outputOption,
                outputFormatOption,
                profileOption,
                verboseOption,
                noPluginOption);
        }

        Option<bool>? versionOption = null;
        if (enableRootVersionOption)
        {
            versionOption = new Option<bool>("--version")
            {
                Description = "Show host and runtime version information.",
                Recursive = false,
            };
            rootCommand.Options.Add(versionOption);
        }

        var commandBindings = new Dictionary<Command, CommandNodeBinding>();
        foreach (var descriptor in rootDescriptors)
        {
            var cliCommand = CreateCommand(descriptor, commandBindings);
            rootCommand.Subcommands.Add(cliCommand);
        }

        return new AdaptedCommandTree(rootCommand, globalOptions, versionOption, commandBindings);
    }

    private static Command CreateCommand(
        CommandDescriptor descriptor,
        Dictionary<Command, CommandNodeBinding> commandBindings)
    {
        var command = new Command(descriptor.Name, descriptor.Description)
        {
            Hidden = descriptor.Hidden,
            TreatUnmatchedTokensAsErrors = !descriptor.AllowUnmatchedTokens,
        };

        foreach (var alias in descriptor.Aliases)
        {
            command.Aliases.Add(alias);
        }

        // Group-only parent commands render help when invoked cleanly, while executable commands
        // (including executable parent commands that also declare subcommands) get a non-null marker action
        // so System.CommandLine does not emit "Required command was not provided." Both keep ClearsParseErrors = false.
        command.Action = descriptor.HasExecutionBody
            ? ExecutableCommandMarkerAction.Instance
            : GroupHelpAction.Instance;

        var optionBindings = new List<OptionSymbolBinding>(descriptor.Options.Count);
        var shadowsGlobalOutput = false;

        foreach (var optDesc in descriptor.Options)
        {
            if (optDesc.AllNames.Contains(GlobalOptionNames.Output, StringComparer.Ordinal))
            {
                shadowsGlobalOutput = true;
            }

            var cliOption = CreateOption(optDesc);
            command.Options.Add(cliOption);
            optionBindings.Add(new OptionSymbolBinding(optDesc, cliOption));
        }

        var argumentBindings = new List<ArgumentSymbolBinding>(descriptor.Arguments.Count);
        foreach (var argDesc in descriptor.Arguments)
        {
            var cliArgument = CreateArgument(argDesc);
            command.Arguments.Add(cliArgument);
            argumentBindings.Add(new ArgumentSymbolBinding(argDesc, cliArgument));
        }

        commandBindings[command] = new CommandNodeBinding(
            descriptor,
            optionBindings,
            argumentBindings,
            shadowsGlobalOutput);

        foreach (var subDescriptor in descriptor.SubCommands)
        {
            var subCommand = CreateCommand(subDescriptor, commandBindings);
            command.Subcommands.Add(subCommand);
        }

        return command;
    }

    private static Option CreateOption(OptionDescriptor descriptor)
    {
        var aliases = descriptor.Aliases.Count > 0 ? descriptor.Aliases.ToArray() : [];

        if (descriptor.IsSwitch)
        {
            if (descriptor.ValueType == typeof(bool))
            {
                var boolOption = new Option<bool>(descriptor.Name, aliases)
                {
                    Description = descriptor.Description,
                    Required = descriptor.Required,
                    Hidden = descriptor.Hidden,
                    HelpName = descriptor.ValueName,
                    AllowMultipleArgumentsPerToken = false,
                };
                return boolOption;
            }

            var nullableBoolOption = new Option<bool?>(descriptor.Name, aliases)
            {
                Description = descriptor.Description,
                Required = descriptor.Required,
                Hidden = descriptor.Hidden,
                HelpName = descriptor.ValueName,
                Arity = ArgumentArity.ZeroOrOne,
                AllowMultipleArgumentsPerToken = false,
                CustomParser = static result => ParseNullableBoolSwitch(result),
            };
            return nullableBoolOption;
        }

        if (descriptor.IsCollection)
        {
            var collectionOption = new Option<object?>(descriptor.Name, aliases)
            {
                Description = descriptor.Description,
                Required = descriptor.Required,
                Hidden = descriptor.Hidden,
                HelpName = descriptor.ValueName,
                // OneOrMore ensures each occurrence requires a value, while Required controls whether the option itself is mandatory.
                Arity = ArgumentArity.OneOrMore,
                // Critical: prevents multi-value options (e.g., -H "A:1") from swallowing trailing positional arguments.
                AllowMultipleArgumentsPerToken = false,
                CustomParser = result => ParseCollectionValue(result, descriptor.ValueType),
            };
            AddEnumCompletionsIfApplicable(collectionOption, descriptor.ValueType);
            return collectionOption;
        }

        var singleOption = new Option<object?>(descriptor.Name, aliases)
        {
            Description = descriptor.Description,
            Required = descriptor.Required,
            Hidden = descriptor.Hidden,
            HelpName = descriptor.ValueName,
            Arity = ArgumentArity.ExactlyOne,
            AllowMultipleArgumentsPerToken = false,
            CustomParser = result => ParseSingleValue(result, descriptor.ValueType),
        };
        AddEnumCompletionsIfApplicable(singleOption, descriptor.ValueType);

        return singleOption;
    }

    private static Argument CreateArgument(ArgumentDescriptor descriptor)
    {
        if (descriptor.IsCollection)
        {
            var collectionArg = new Argument<object?>(descriptor.Name)
            {
                Description = descriptor.Description,
                Arity = descriptor.Required ? ArgumentArity.OneOrMore : ArgumentArity.ZeroOrMore,
                CustomParser = result => ParseCollectionValue(result, descriptor.ValueType),
            };
            AddEnumCompletionsIfApplicable(collectionArg, descriptor.ValueType);
            return collectionArg;
        }

        var singleArg = new Argument<object?>(descriptor.Name)
        {
            Description = descriptor.Description,
            Arity = descriptor.Required ? ArgumentArity.ExactlyOne : ArgumentArity.ZeroOrOne,
            CustomParser = result => ParseSingleValue(result, descriptor.ValueType),
        };
        AddEnumCompletionsIfApplicable(singleArg, descriptor.ValueType);
        return singleArg;
    }

    private static void AddStaticCompletions(Option option, string[] values)
    {
        option.CompletionSources.Add(ctx => FilterCompletions(values, ctx.WordToComplete));
    }

    private static void AddEnumCompletionsIfApplicable(Option option, Type valueType)
    {
        var enumValues = GetEnumCompletionValues(valueType);
        if (enumValues is not null)
        {
            option.CompletionSources.Add(ctx => FilterCompletions(enumValues, ctx.WordToComplete));
        }
    }

    private static void AddEnumCompletionsIfApplicable(Argument argument, Type valueType)
    {
        var enumValues = GetEnumCompletionValues(valueType);
        if (enumValues is not null)
        {
            argument.CompletionSources.Add(ctx => FilterCompletions(enumValues, ctx.WordToComplete));
        }
    }

    private static string[]? GetEnumCompletionValues(Type valueType)
    {
        var target = Nullable.GetUnderlyingType(valueType) ?? valueType;
        if (!target.IsEnum && valueType.IsGenericType)
        {
            var genericArgs = valueType.GetGenericArguments();
            if (genericArgs.Length == 1)
            {
                target = Nullable.GetUnderlyingType(genericArgs[0]) ?? genericArgs[0];
            }
        }
        else if (!target.IsEnum && valueType.IsArray && valueType.GetElementType() is { } elem)
        {
            target = Nullable.GetUnderlyingType(elem) ?? elem;
        }

        return target.IsEnum
            ? Enum.GetNames(target).Select(static n => n.ToLowerInvariant()).ToArray()
            : null;
    }

    private static IEnumerable<CompletionItem> FilterCompletions(string[] values, string? wordToComplete)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrEmpty(wordToComplete) ||
                value.StartsWith(wordToComplete, StringComparison.OrdinalIgnoreCase))
            {
                yield return new CompletionItem(value);
            }
        }
    }

    private static bool? ParseNullableBoolSwitch(ArgumentResult result)
    {
        if (result.Tokens.Count == 0)
        {
            return true;
        }

        var raw = result.Tokens[0].Value;
        if (bool.TryParse(raw, out var parsed))
        {
            return parsed;
        }

        result.AddError($"Cannot parse '{raw}' as a boolean ('true' or 'false').");
        return null;
    }

    private static object? ParseSingleValue(ArgumentResult result, Type targetType)
    {
        if (result.Tokens.Count == 0)
        {
            return null;
        }

        var raw = result.Tokens[0].Value;
        if (ValueConverter.TryConvertSingle(raw, targetType, out var converted, out var errorMessage))
        {
            return converted;
        }

        result.AddError(errorMessage ?? $"Invalid value '{raw}'.");
        return null;
    }

    private static object? ParseCollectionValue(ArgumentResult result, Type targetCollectionType)
    {
        var rawValues = new string[result.Tokens.Count];
        for (var i = 0; i < result.Tokens.Count; i++)
        {
            rawValues[i] = result.Tokens[i].Value;
        }

        if (ValueConverter.TryConvertCollection(rawValues, targetCollectionType, out var converted, out var errorMessage))
        {
            return converted;
        }

        result.AddError(errorMessage ?? "Invalid collection value.");
        return null;
    }
}

internal sealed class ExecutableCommandMarkerAction : SynchronousCommandLineAction
{
    public static ExecutableCommandMarkerAction Instance { get; } = new();

    public override int Invoke(ParseResult parseResult) => 0;
}

internal sealed class GroupHelpAction : SynchronousCommandLineAction
{
    public static GroupHelpAction Instance { get; } = new();

    public override int Invoke(ParseResult parseResult)
    {
        return new HelpAction().Invoke(parseResult);
    }
}

internal sealed record AdaptedCommandTree(
    RootCommand RootCommand,
    GlobalOptionBindings? GlobalOptions,
    Option<bool>? VersionOption,
    IReadOnlyDictionary<Command, CommandNodeBinding> CommandBindings);

internal sealed record GlobalOptionBindings(
    Option<string?> OutputOption,
    Option<string?> OutputFormatOption,
    Option<string?> ProfileOption,
    Option<bool> VerboseOption,
    Option<bool> NoPluginOption);

internal sealed record CommandNodeBinding(
    CommandDescriptor Descriptor,
    IReadOnlyList<OptionSymbolBinding> Options,
    IReadOnlyList<ArgumentSymbolBinding> Arguments,
    bool ShadowsGlobalOutput);

internal sealed record OptionSymbolBinding(
    OptionDescriptor Descriptor,
    Option CliOption);

internal sealed record ArgumentSymbolBinding(
    ArgumentDescriptor Descriptor,
    Argument CliArgument);
