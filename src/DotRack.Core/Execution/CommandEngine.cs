using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using System.ComponentModel.DataAnnotations;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Abstractions.Security;
using DotRack.Core.Commands;
using DotRack.Core.Output;
using DotRack.Core.Parsing;
using DotRack.Core.Security;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.Core.Execution;

/// <summary>
/// Parses command-line arguments, activates and validates DotRack commands from a pre-built <see cref="IServiceProvider"/>,
/// enforces <c>stdout</c>/<c>stderr</c> separation, and maps outcomes to standard <see cref="ExitCodes"/>.
/// </summary>
public sealed class CommandEngine
{
    private readonly IReadOnlyList<CommandDescriptor> _rootCommands;

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandEngine"/> class from a validated list of root descriptors.
    /// </summary>
    /// <param name="rootCommands">The validated root command descriptors produced by <see cref="CommandRegistry.Build"/>.</param>
    public CommandEngine(IReadOnlyList<CommandDescriptor> rootCommands)
    {
        ArgumentNullException.ThrowIfNull(rootCommands);
        _rootCommands = rootCommands;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandEngine"/> class by building a <see cref="CommandRegistry"/>.
    /// </summary>
    /// <param name="registry">The command registry to build.</param>
    public CommandEngine(CommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _rootCommands = registry.Build();
    }

    /// <summary>
    /// Gets the validated root command descriptors handled by this engine.
    /// </summary>
    public IReadOnlyList<CommandDescriptor> RootCommands => _rootCommands;

    /// <summary>
    /// Parses and executes a CLI command invocation and returns a standard exit code (<c>0</c>, <c>1</c>, <c>2</c>, or <c>130</c>).
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="options">The invocation options containing services, configuration, host metadata, and I/O writers.</param>
    /// <param name="cancellationToken">A cancellation token triggered on process interruption.</param>
    /// <returns>The standard process exit code.</returns>
    public async Task<int> InvokeAsync(
        IReadOnlyList<string> args,
        CommandInvocationOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(options);

        var stage0 = Stage0ArgumentParser.Parse(
            args,
            options.GetEnvironmentVariable,
            options.Host.EnvironmentVariablePrefix);

        var adapted = SystemCommandLineAdapter.Build(
            _rootCommands,
            $"{options.Host.ApplicationName} CLI ({options.Host.CommandName})",
            options.IncludeHostGlobalOptions,
            enableRootVersionOption: options.VersionHandler is not null);

        var parserConfig = new ParserConfiguration
        {
            EnablePosixBundling = true,
        };

        var parseResult = adapted.RootCommand.Parse(args, parserConfig);
        ConfigureInvocation(parseResult, options);

        // Explicit help requested (-h/-?/--help) takes precedence over --version and executes cleanly with exit code 0.
        if (parseResult.Action is HelpAction helpAction &&
            (helpAction.ClearsParseErrors || parseResult.Errors.Count == 0))
        {
            helpAction.Invoke(parseResult);
            return ExitCodes.Success;
        }

        if (parseResult.Errors.Count > 0)
        {
            var errorFormat = stage0.OutputFormat ?? options.DefaultOutputFormat;
            var errorWriter = OutputWriterFactory.Create(
                errorFormat,
                options.StandardOutput,
                options.StandardError,
                options.JsonSerializerOptions);

            WriteParseErrors(parseResult, adapted, errorWriter);
            return ExitCodes.UsageError;
        }

        adapted.CommandBindings.TryGetValue(parseResult.CommandResult.Command, out var matchedBinding);

        if (!TryResolveGlobalState(
                parseResult,
                adapted.GlobalOptions,
                options,
                out var resolvedFormat,
                out var resolvedProfile,
                out var resolvedVerbose,
                out var globalOptionError,
                out var globalOptionName))
        {
            var errorWriter = OutputWriterFactory.Create(
                options.DefaultOutputFormat,
                options.StandardOutput,
                options.StandardError,
                options.JsonSerializerOptions);

            var commandLabel = matchedBinding?.Descriptor.FullPath ?? options.Host.CommandName;
            errorWriter.WriteError($"Error [{commandLabel} ({globalOptionName})]: {globalOptionError}");
            return ExitCodes.UsageError;
        }

        var outputWriter = OutputWriterFactory.Create(
            resolvedFormat,
            options.StandardOutput,
            options.StandardError,
            options.JsonSerializerOptions);

        // Handle unified root --version option if configured.
        if (IsRootVersionRequested(parseResult, adapted) && options.VersionHandler is not null)
        {
            var versionContext = new CommandContext(
                resolvedFormat,
                outputWriter,
                options.Services,
                options.Configuration,
                options.Host,
                options.Paths,
                resolvedVerbose,
                resolvedProfile,
                parseResult.UnmatchedTokens,
                CollectGlobalSuppliedOptions(parseResult, adapted.GlobalOptions, adapted.VersionOption),
                new Dictionary<string, object?>(StringComparer.Ordinal),
                new Dictionary<string, object?>(StringComparer.Ordinal),
                ResolveStreams(options),
                ResolveSecrets(options));

            return await ExecuteHandlerSafeAsync(
                options.Host.CommandName,
                () => options.VersionHandler(versionContext, cancellationToken),
                outputWriter,
                resolvedVerbose,
                cancellationToken).ConfigureAwait(false);
        }

        // Root command invoked with no subcommand, or group-only parent command without execution body -> render help, exit 0.
        if (matchedBinding is null || !matchedBinding.Descriptor.HasExecutionBody)
        {
            var fallbackHelp = new HelpAction();
            fallbackHelp.Invoke(parseResult);
            return ExitCodes.Success;
        }

        return await ExecuteBoundCommandAsync(
            parseResult,
            adapted,
            matchedBinding,
            resolvedFormat,
            resolvedProfile,
            resolvedVerbose,
            outputWriter,
            options,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteBoundCommandAsync(
        ParseResult parseResult,
        AdaptedCommandTree adapted,
        CommandNodeBinding binding,
        OutputFormat format,
        string activeProfile,
        bool isVerbose,
        IOutputWriter outputWriter,
        CommandInvocationOptions options,
        CancellationToken cancellationToken)
    {
        var descriptor = binding.Descriptor;
        var suppliedOptions = CollectGlobalSuppliedOptions(parseResult, adapted.GlobalOptions, adapted.VersionOption);
        var optionValues = new Dictionary<string, object?>(StringComparer.Ordinal);
        var argumentValues = new Dictionary<string, object?>(StringComparer.Ordinal);
        var explicitOptionBindings = new List<(OptionDescriptor Descriptor, object? Value)>();
        var explicitArgumentBindings = new List<(ArgumentDescriptor Descriptor, object? Value)>();

        foreach (var optBinding in binding.Options)
        {
            var optResult = parseResult.GetResult(optBinding.CliOption);
            var isExplicit = optResult is { Implicit: false };
            var value = ExtractOptionValue(parseResult, optBinding, optResult);

            if (isExplicit)
            {
                foreach (var alias in optBinding.Descriptor.AllNames)
                {
                    suppliedOptions.Add(alias);
                }

                explicitOptionBindings.Add((optBinding.Descriptor, value));
            }
            else if (optBinding.Descriptor.HasDefaultValue)
            {
                value = optBinding.Descriptor.DefaultValue;
            }

            if (isExplicit || optBinding.Descriptor.HasDefaultValue)
            {
                foreach (var alias in optBinding.Descriptor.AllNames)
                {
                    optionValues[alias] = value;
                }
            }
        }

        foreach (var argBinding in binding.Arguments)
        {
            var argResult = parseResult.GetResult(argBinding.CliArgument);
            var isExplicit = argResult is { Implicit: false } && argResult.Tokens.Count > 0;
            var value = ExtractArgumentValue(parseResult, argBinding, argResult);

            if (isExplicit)
            {
                explicitArgumentBindings.Add((argBinding.Descriptor, value));
                argumentValues[argBinding.Descriptor.Name] = value;
            }
            else if (argBinding.Descriptor.HasDefaultValue)
            {
                argumentValues[argBinding.Descriptor.Name] = argBinding.Descriptor.DefaultValue;
            }
        }

        var context = new CommandContext(
            format,
            outputWriter,
            options.Services,
            options.Configuration,
            options.Host,
            options.Paths,
            isVerbose,
            activeProfile,
            parseResult.UnmatchedTokens,
            suppliedOptions,
            optionValues,
            argumentValues,
            ResolveStreams(options),
            ResolveSecrets(options));

        if (descriptor.CommandType is not null)
        {
            ICommand? commandInstance = null;
            var createdDirectly = false;

            try
            {
                var resolved = options.Services.GetService(descriptor.CommandType);
                if (resolved is ICommand existingCommand)
                {
                    commandInstance = existingCommand;
                }
                else
                {
                    commandInstance = (ICommand)ActivatorUtilities.CreateInstance(options.Services, descriptor.CommandType);
                    createdDirectly = true;
                }

                // Bind explicitly supplied options and arguments without clobbering C# property initializers.
                foreach (var (optDesc, value) in explicitOptionBindings)
                {
                    optDesc.Property?.SetValue(commandInstance, value);
                }

                foreach (var (argDesc, value) in explicitArgumentBindings)
                {
                    argDesc.Property?.SetValue(commandInstance, value);
                }

                // Validate DataAnnotations + IValidatableObject before execution.
                var validationResults = new List<ValidationResult>();
                var validationContext = new ValidationContext(commandInstance, options.Services, items: null);
                if (!Validator.TryValidateObject(commandInstance, validationContext, validationResults, validateAllProperties: true))
                {
                    WriteValidationErrors(descriptor, validationResults, outputWriter);
                    return ExitCodes.UsageError;
                }

                return await ExecuteHandlerSafeAsync(
                    descriptor.FullPath,
                    () => commandInstance.ExecuteAsync(context, cancellationToken),
                    outputWriter,
                    isVerbose,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return ExitCodes.Cancelled;
            }
            catch (CommandUsageException ex)
            {
                WriteUsageException(descriptor.FullPath, ex, outputWriter);
                return ExitCodes.UsageError;
            }
            catch (Exception ex)
            {
                WriteRuntimeException(descriptor.FullPath, ex, outputWriter, isVerbose);
                return ExitCodes.RuntimeError;
            }
            finally
            {
                if (createdDirectly && commandInstance is not null)
                {
                    if (commandInstance is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    }
                    else if (commandInstance is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
            }
        }

        if (descriptor.Handler is null)
        {
            var fallbackHelp = new HelpAction();
            fallbackHelp.Invoke(parseResult);
            return ExitCodes.Success;
        }

        return await ExecuteHandlerSafeAsync(
            descriptor.FullPath,
            () => descriptor.Handler(context, cancellationToken),
            outputWriter,
            isVerbose,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteHandlerSafeAsync(
        string commandLabel,
        Func<Task<int>> invoke,
        IOutputWriter outputWriter,
        bool isVerbose,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await invoke().ConfigureAwait(false);
        }
        catch (CommandUsageException ex)
        {
            WriteUsageException(commandLabel, ex, outputWriter);
            return ExitCodes.UsageError;
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            WriteRuntimeException(commandLabel, ex, outputWriter, isVerbose);
            return ExitCodes.RuntimeError;
        }
    }

    private static void ConfigureInvocation(ParseResult parseResult, CommandInvocationOptions options)
    {
        parseResult.InvocationConfiguration.EnableDefaultExceptionHandler = false;
        parseResult.InvocationConfiguration.Output = options.StandardOutput;
        parseResult.InvocationConfiguration.Error = options.StandardError;
    }

    private static bool IsRootVersionRequested(ParseResult parseResult, AdaptedCommandTree adapted)
    {
        if (adapted.VersionOption is null)
        {
            return false;
        }

        if (parseResult.CommandResult.Command != adapted.RootCommand)
        {
            return false;
        }

        var result = parseResult.GetResult(adapted.VersionOption);
        return result is { Implicit: false } && parseResult.GetValue(adapted.VersionOption);
    }

    private static bool TryResolveGlobalState(
        ParseResult parseResult,
        GlobalOptionBindings? globalOptions,
        CommandInvocationOptions options,
        out OutputFormat resolvedFormat,
        out string resolvedProfile,
        out bool resolvedVerbose,
        out string? errorMessage,
        out string? errorOptionName)
    {
        var envLookup = options.GetEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var prefix = options.Host.EnvironmentVariablePrefix.EndsWith('_')
            ? options.Host.EnvironmentVariablePrefix
            : $"{options.Host.EnvironmentVariablePrefix}_";

        var envFormatRaw = envLookup($"{prefix}OUTPUT");
        var envProfile = envLookup($"{prefix}PROFILE");
        var envVerboseRaw = envLookup($"{prefix}VERBOSE");

        resolvedFormat = Stage0ArgumentParser.TryParseOutputFormat(envFormatRaw, out var parsedEnvFormat)
            ? parsedEnvFormat
            : options.DefaultOutputFormat;
        resolvedProfile = !string.IsNullOrWhiteSpace(envProfile)
            ? envProfile.Trim()
            : options.DefaultProfile;
        resolvedVerbose = Stage0ArgumentParser.ParseTruthy(envVerboseRaw) || options.DefaultVerbose;
        errorMessage = null;
        errorOptionName = null;

        if (globalOptions is null)
        {
            return true;
        }

        var profileResult = parseResult.GetResult(globalOptions.ProfileOption);
        if (profileResult is { Implicit: false })
        {
            var cliProfile = parseResult.GetValue(globalOptions.ProfileOption);
            if (string.IsNullOrWhiteSpace(cliProfile))
            {
                errorOptionName = GlobalOptionNames.Profile;
                errorMessage = "Profile name cannot be empty.";
                return false;
            }

            resolvedProfile = cliProfile.Trim();
        }

        var verboseResult = parseResult.GetResult(globalOptions.VerboseOption);
        if (verboseResult is { Implicit: false })
        {
            resolvedVerbose = parseResult.GetValue(globalOptions.VerboseOption);
        }

        var outputFormatResult = parseResult.GetResult(globalOptions.OutputFormatOption);
        if (outputFormatResult is { Implicit: false })
        {
            var rawFormat = parseResult.GetValue(globalOptions.OutputFormatOption);
            if (!Stage0ArgumentParser.TryParseOutputFormat(rawFormat, out resolvedFormat))
            {
                errorOptionName = GlobalOptionNames.OutputFormat;
                errorMessage = $"Invalid output format '{rawFormat}'. Expected 'text' or 'json'.";
                return false;
            }

            return true;
        }

        var globalOutputResult = parseResult.GetResult(globalOptions.OutputOption);
        if (globalOutputResult is { Implicit: false })
        {
            var rawOutput = parseResult.GetValue(globalOptions.OutputOption);
            if (!Stage0ArgumentParser.TryParseOutputFormat(rawOutput, out resolvedFormat))
            {
                errorOptionName = GlobalOptionNames.Output;
                errorMessage = $"Invalid output format '{rawOutput}'. Expected 'text' or 'json'.";
                return false;
            }

            return true;
        }

        return true;
    }

    private static HashSet<string> CollectGlobalSuppliedOptions(
        ParseResult parseResult,
        GlobalOptionBindings? globalOptions,
        Option<bool>? versionOption)
    {
        var supplied = new HashSet<string>(StringComparer.Ordinal);

        if (globalOptions is not null)
        {
            if (parseResult.GetResult(globalOptions.OutputOption) is { Implicit: false })
            {
                supplied.Add(GlobalOptionNames.Output);
            }

            if (parseResult.GetResult(globalOptions.OutputFormatOption) is { Implicit: false })
            {
                supplied.Add(GlobalOptionNames.OutputFormat);
            }

            if (parseResult.GetResult(globalOptions.ProfileOption) is { Implicit: false })
            {
                supplied.Add(GlobalOptionNames.Profile);
            }

            if (parseResult.GetResult(globalOptions.VerboseOption) is { Implicit: false })
            {
                supplied.Add(GlobalOptionNames.Verbose);
            }

            if (parseResult.GetResult(globalOptions.NoPluginOption) is { Implicit: false })
            {
                supplied.Add(GlobalOptionNames.NoPlugin);
            }
        }

        if (versionOption is not null && parseResult.GetResult(versionOption) is { Implicit: false })
        {
            supplied.Add("--version");
        }

        return supplied;
    }

    private static object? ExtractOptionValue(
        ParseResult parseResult,
        OptionSymbolBinding binding,
        OptionResult? optResult)
    {
        if (optResult is null || optResult.Implicit)
        {
            return null;
        }

        if (binding.CliOption is Option<bool> boolOption)
        {
            return parseResult.GetValue(boolOption);
        }

        if (binding.CliOption is Option<bool?> nullableBoolOption)
        {
            return parseResult.GetValue(nullableBoolOption);
        }

        if (binding.CliOption is Option<object?> objectOption)
        {
            return parseResult.GetValue(objectOption);
        }

        return null;
    }

    private static object? ExtractArgumentValue(
        ParseResult parseResult,
        ArgumentSymbolBinding binding,
        ArgumentResult? argResult)
    {
        if (argResult is null || argResult.Implicit || argResult.Tokens.Count == 0)
        {
            return null;
        }

        if (binding.CliArgument is Argument<object?> objectArg)
        {
            return parseResult.GetValue(objectArg);
        }

        return null;
    }

    private static void WriteParseErrors(
        ParseResult parseResult,
        AdaptedCommandTree adapted,
        IOutputWriter outputWriter)
    {
        var commandPath = adapted.CommandBindings.TryGetValue(parseResult.CommandResult.Command, out var matched)
            ? matched.Descriptor.FullPath
            : parseResult.CommandResult.Command.Name;

        foreach (var error in parseResult.Errors)
        {
            var symbolName = ResolveErrorSymbolName(error.SymbolResult);
            var attribution = string.IsNullOrWhiteSpace(symbolName)
                ? commandPath
                : $"{commandPath} ({symbolName})";
            outputWriter.WriteError($"Error [{attribution}]: {error.Message}");
        }
    }

    private static string? ResolveErrorSymbolName(SymbolResult? symbolResult)
    {
        return symbolResult switch
        {
            OptionResult optResult => optResult.Option.Name,
            ArgumentResult argResult => argResult.Parent is OptionResult parentOpt
                ? parentOpt.Option.Name
                : argResult.Argument.Name,
            _ => null,
        };
    }

    private static void WriteValidationErrors(
        CommandDescriptor descriptor,
        List<ValidationResult> validationResults,
        IOutputWriter outputWriter)
    {
        var propertyToCliToken = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var opt in descriptor.Options)
        {
            if (opt.Property is not null)
            {
                propertyToCliToken[opt.Property.Name] = opt.Name;
            }
        }

        foreach (var arg in descriptor.Arguments)
        {
            if (arg.Property is not null)
            {
                propertyToCliToken[arg.Property.Name] = arg.Name;
            }
        }

        foreach (var result in validationResults)
        {
            var members = result.MemberNames
                .Where(static m => !string.IsNullOrWhiteSpace(m))
                .Select(m => propertyToCliToken.TryGetValue(m, out var cliName) ? $"{cliName} ({m})" : m)
                .ToArray();

            var attribution = members.Length > 0
                ? $"{descriptor.FullPath} ({string.Join(", ", members)})"
                : descriptor.FullPath;

            var message = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? "Validation failed."
                : result.ErrorMessage;

            outputWriter.WriteError($"Error [{attribution}]: {message}");
        }
    }

    private static void WriteUsageException(
        string fallbackCommandPath,
        CommandUsageException ex,
        IOutputWriter outputWriter)
    {
        var commandName = string.IsNullOrWhiteSpace(ex.CommandName) ? fallbackCommandPath : ex.CommandName;
        var attribution = string.IsNullOrWhiteSpace(ex.MemberName)
            ? commandName
            : $"{commandName} ({ex.MemberName})";

        outputWriter.WriteError($"Error [{attribution}]: {ex.Message}");
    }

    private static ICommandStreams ResolveStreams(CommandInvocationOptions options)
    {
        if (options.Streams is not null)
        {
            return options.Streams;
        }

        if (options.Services.GetService<ICommandStreams>() is { } registeredStreams)
        {
            return registeredStreams;
        }

        if (ReferenceEquals(options.StandardOutput, Console.Out) &&
            ReferenceEquals(options.StandardError, Console.Error))
        {
            return ConsoleCommandStreams.Instance;
        }

        return new InjectedCommandStreams(
            fallbackOutputWriter: options.StandardOutput,
            fallbackErrorWriter: options.StandardError);
    }

    private static ISecretStore ResolveSecrets(CommandInvocationOptions options)
    {
        if (options.Secrets is not null)
        {
            return options.Secrets;
        }

        if (options.Services.GetService<ISecretStore>() is { } registeredSecrets)
        {
            return registeredSecrets;
        }

        return new CrossPlatformSecretStore(options.Paths, options.StandardError);
    }

    private static void WriteRuntimeException(
        string commandPath,
        Exception ex,
        IOutputWriter outputWriter,
        bool isVerbose)
    {
        outputWriter.WriteError($"Error [{commandPath}]: {ex.Message}");
        if (isVerbose)
        {
            outputWriter.WriteDiagnostic(ex.ToString());
        }
    }
}
