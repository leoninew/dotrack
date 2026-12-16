using System.Collections;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Host;
using DotRack.Abstractions.Output;
using DotRack.Core.Commands;
using DotRack.Core.Configuration;
using DotRack.Core.Execution;
using DotRack.Core.Hosting.Commands;
using DotRack.Core.Parsing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DotRack.Core.Hosting;

/// <summary>
/// Reusable host bootstrapper for both the official <c>dotrack</c> global tool and custom white-label CLIs.
/// Orchestrates Stage 0 early parsing, platform path resolution, 5-layer configuration, optional plugin hooks
/// (bypassed under <c>--no-plugin</c>), single-pass DI container construction, stderr-only logging, and command execution.
/// </summary>
public sealed class DotRackHostBuilder
{
    private readonly Dictionary<string, string> _defaultConfig = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action<IServiceCollection, IConfiguration>> _serviceConfigurators = [];
    private readonly List<Action<CommandRegistry>> _commandConfigurators = [];
    private readonly List<IPluginBootstrapHook> _pluginHooks = [];

    private string _applicationName = "DotRack";
    private string _commandName = "dotrack";
    private string _environmentVariablePrefix = "DOTRACK_";
    private string? _version;
    private string? _explicitHomeDirectory;
    private HostPlatform? _platformOverride;
    private Func<IDictionary<string, string?>>? _environmentProvider;
    private Func<Environment.SpecialFolder, string>? _specialFolderProvider;
    private TextWriter _standardOutput = Console.Out;
    private TextWriter _standardError = Console.Error;
    private bool _includeBuiltInCommands = true;

    /// <summary>Sets the display application name (default: <c>"DotRack"</c>).</summary>
    public DotRackHostBuilder UseApplicationName(string applicationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        _applicationName = applicationName.Trim();
        return this;
    }

    /// <summary>Sets the CLI command and platform directory name (default: <c>"dotrack"</c>).</summary>
    public DotRackHostBuilder UseCommandName(string commandName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        _commandName = commandName.Trim();
        return this;
    }

    /// <summary>Sets the environment variable prefix (default: <c>"DOTRACK_"</c>).</summary>
    public DotRackHostBuilder UseEnvironmentVariablePrefix(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        var trimmed = prefix.Trim();
        _environmentVariablePrefix = trimmed.EndsWith('_') ? trimmed : $"{trimmed}_";
        return this;
    }

    /// <summary>Sets the host semantic version string.</summary>
    public DotRackHostBuilder UseVersion(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        _version = version.Trim();
        return this;
    }

    /// <summary>Sets an explicit home directory override (highest path precedence).</summary>
    public DotRackHostBuilder UseHomeDirectory(string homeDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        _explicitHomeDirectory = homeDirectory.Trim();
        return this;
    }

    /// <summary>Overrides OS platform detection for deterministic path resolution and testing.</summary>
    public DotRackHostBuilder UsePlatform(HostPlatform platform)
    {
        _platformOverride = platform;
        return this;
    }

    /// <summary>Injects an isolated environment variable provider (avoids touching process environment in tests).</summary>
    public DotRackHostBuilder UseEnvironmentVariables(Func<IDictionary<string, string?>> environmentProvider)
    {
        ArgumentNullException.ThrowIfNull(environmentProvider);
        _environmentProvider = environmentProvider;
        return this;
    }

    /// <summary>Injects a static dictionary of environment variables for isolated execution or testing.</summary>
    public DotRackHostBuilder UseEnvironmentVariables(IReadOnlyDictionary<string, string?> environmentVariables)
    {
        ArgumentNullException.ThrowIfNull(environmentVariables);
        _environmentProvider = () => new Dictionary<string, string?>(environmentVariables, StringComparer.OrdinalIgnoreCase);
        return this;
    }

    /// <summary>Injects a custom special folder resolver for isolated path tests.</summary>
    public DotRackHostBuilder UseSpecialFolders(Func<Environment.SpecialFolder, string> specialFolderProvider)
    {
        ArgumentNullException.ThrowIfNull(specialFolderProvider);
        _specialFolderProvider = specialFolderProvider;
        return this;
    }

    /// <summary>Sets the standard output writer reserved for business results and help text.</summary>
    public DotRackHostBuilder UseStandardOutput(TextWriter standardOutput)
    {
        ArgumentNullException.ThrowIfNull(standardOutput);
        _standardOutput = standardOutput;
        return this;
    }

    /// <summary>Sets the standard error writer reserved for logs, diagnostics, warnings, and errors.</summary>
    public DotRackHostBuilder UseStandardError(TextWriter standardError)
    {
        ArgumentNullException.ThrowIfNull(standardError);
        _standardError = standardError;
        return this;
    }

    /// <summary>Registers a default configuration key-value pair in Layer 1 (<c>Default</c>).</summary>
    public DotRackHostBuilder UseDefaultConfiguration(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _defaultConfig[key] = value;
        return this;
    }

    /// <summary>Registers multiple default configuration entries in Layer 1 (<c>Default</c>).</summary>
    public DotRackHostBuilder UseDefaultConfiguration(IReadOnlyDictionary<string, string> defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        foreach (var (key, value) in defaults)
        {
            _defaultConfig[key] = value;
        }

        return this;
    }

    /// <summary>Registers additional dependency injection services with access to the merged <see cref="IConfiguration"/>.</summary>
    public DotRackHostBuilder ConfigureServices(Action<IServiceCollection, IConfiguration> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceConfigurators.Add(configure);
        return this;
    }

    /// <summary>Configures the host <see cref="CommandRegistry"/>.</summary>
    public DotRackHostBuilder ConfigureCommands(Action<CommandRegistry> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _commandConfigurators.Add(configure);
        return this;
    }

    /// <summary>Registers a declarative command type directly on the host.</summary>
    public DotRackHostBuilder AddCommand<TCommand>()
        where TCommand : class, ICommand
    {
        _commandConfigurators.Add(static registry => registry.AddCommand<TCommand>());
        return this;
    }

    /// <summary>Registers a programmatic command directly on the host.</summary>
    public DotRackHostBuilder AddCommand(string name, Action<ICommandBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        _commandConfigurators.Add(registry => registry.AddCommand(name, configure));
        return this;
    }

    /// <summary>Registers a plugin bootstrap hook that is automatically skipped under <c>--no-plugin</c>.</summary>
    public DotRackHostBuilder AddPluginBootstrapHook(IPluginBootstrapHook hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _pluginHooks.Add(hook);
        return this;
    }

    /// <summary>Registers a delegate plugin bootstrap hook that is automatically skipped under <c>--no-plugin</c>.</summary>
    public DotRackHostBuilder AddPluginBootstrapHook(Action<PluginBootstrapContext> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _pluginHooks.Add(new DelegatePluginBootstrapHook(configure));
        return this;
    }

    /// <summary>Disables registration of built-in <c>version</c> and <c>config</c> commands.</summary>
    public DotRackHostBuilder DisableBuiltInCommands()
    {
        _includeBuiltInCommands = false;
        return this;
    }

    /// <summary>
    /// Executes a complete CLI host lifecycle for <paramref name="args"/> and returns the standard exit code.
    /// </summary>
    public async Task<int> RunAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        var envMap = CaptureEnvironmentMap();
        string? EnvLookup(string key) => envMap.TryGetValue(key, out var val) ? val : null;

        var metadata = new HostMetadata
        {
            ApplicationName = _applicationName,
            CommandName = _commandName,
            EnvironmentVariablePrefix = _environmentVariablePrefix,
            Version = _version ?? new HostMetadata().Version,
            HostApiVersion = HostApiVersion.Current,
        };

        // Stage 0: Early parse before path/config/plugin bootstrap.
        var stage0 = Stage0ArgumentParser.Parse(args, EnvLookup, metadata.EnvironmentVariablePrefix);

        // Path resolution (zero Assembly.GetEntryAssembly coupling).
        var paths = HostPathsResolver.Resolve(
            applicationDirectoryName: metadata.CommandName.ToLowerInvariant(),
            environmentVariablePrefix: metadata.EnvironmentVariablePrefix,
            getEnvironmentVariable: EnvLookup,
            platform: _platformOverride,
            getSpecialFolder: _specialFolderProvider,
            explicitHomeDirectory: _explicitHomeDirectory);

        // 5-layer configuration merge.
        LayeredConfigurationSnapshot configSnapshot;
        try
        {
            configSnapshot = LayeredConfigurationLoader.Load(
                paths,
                stage0,
                metadata.EnvironmentVariablePrefix,
                _defaultConfig,
                () => envMap);
        }
        catch (CommandUsageException ex)
        {
            _standardError.WriteLine($"Error [{metadata.CommandName}]: {ex.Message}");
            return ExitCodes.UsageError;
        }
        catch (ConfigurationFileException ex)
        {
            _standardError.WriteLine($"Error [{metadata.CommandName}]: {ex.Message}");
            return ExitCodes.RuntimeError;
        }

        var defaultFormat = OutputFormat.Text;
        if (configSnapshot.TryGet(LayeredConfigurationLoader.OutputFormatKey, out var formatEntry) &&
            formatEntry is not null &&
            Stage0ArgumentParser.TryParseOutputFormat(formatEntry.Value, out var configuredFormat))
        {
            defaultFormat = configuredFormat;
        }

        var defaultVerbose = configSnapshot.TryGet(LayeredConfigurationLoader.VerboseKey, out var verboseEntry) &&
                             verboseEntry is not null &&
                             Stage0ArgumentParser.ParseTruthy(verboseEntry.Value);

        var effectiveVerbose = stage0.IsVerbose || defaultVerbose;

        // Prepare services and commands before the single BuildServiceProvider() call.
        var services = new ServiceCollection();
        var commands = new CommandRegistry();

        services.AddSingleton<IHostMetadata>(metadata);
        services.AddSingleton(metadata);
        services.AddSingleton<IHostPaths>(paths);
        services.AddSingleton(paths);
        services.AddSingleton<IConfiguration>(configSnapshot.Configuration);
        services.AddSingleton(configSnapshot.Configuration);
        services.AddSingleton(configSnapshot);
        services.AddSingleton<IConfigManager>(new ConfigManager(paths, configSnapshot));

        // Route all ILogger output strictly to stderr so stdout remains clean for text|json results.
        var minLogLevel = effectiveVerbose ? LogLevel.Debug : LogLevel.Warning;
        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(minLogLevel);
            logging.AddProvider(new StderrLoggerProvider(_standardError, minLogLevel));
        });

        if (_includeBuiltInCommands)
        {
            RegisterBuiltInCommands(commands);
        }

        foreach (var configureServices in _serviceConfigurators)
        {
            configureServices(services, configSnapshot.Configuration);
        }

        foreach (var configureCommands in _commandConfigurators)
        {
            configureCommands(commands);
        }

        // Plugin bootstrap hooks: completely skipped when Stage 0 detects --no-plugin / <PREFIX>NO_PLUGIN=1|true.
        if (!stage0.NoPlugin && _pluginHooks.Count > 0)
        {
            var bootstrapContext = new PluginBootstrapContext(
                stage0,
                metadata,
                paths,
                configSnapshot.Configuration,
                services,
                commands,
                _standardError);

            foreach (var hook in _pluginHooks)
            {
                hook.Configure(bootstrapContext);
            }
        }

        // Single-pass DI container construction (strictly once per invocation).
        await using var serviceProvider = services.BuildServiceProvider();

        var engine = new CommandEngine(commands);
        var invocationOptions = new CommandInvocationOptions
        {
            Services = serviceProvider,
            Configuration = configSnapshot.Configuration,
            Host = metadata,
            Paths = paths,
            StandardOutput = _standardOutput,
            StandardError = _standardError,
            GetEnvironmentVariable = EnvLookup,
            DefaultOutputFormat = defaultFormat,
            DefaultProfile = configSnapshot.ActiveProfile,
            DefaultVerbose = defaultVerbose,
            IncludeHostGlobalOptions = true,
            VersionHandler = _includeBuiltInCommands
                ? static (ctx, _) => Task.FromResult(VersionCommand.WriteVersion(ctx))
                : null,
        };

        return await engine.InvokeAsync(args, invocationOptions, cancellationToken).ConfigureAwait(false);
    }

    private static void RegisterBuiltInCommands(CommandRegistry commands)
    {
        commands
            .AddCommand<VersionCommand>()
            .AddCommand<ConfigCommand>()
            .AddCommand<ConfigGetCommand>()
            .AddCommand<ConfigSetCommand>()
            .AddCommand<ConfigUnsetCommand>()
            .AddCommand<ConfigListCommand>()
            .AddCommand<ConfigResetCommand>()
            .AddCommand<ConfigPathCommand>();
    }

    private Dictionary<string, string?> CaptureEnvironmentMap()
    {
        if (_environmentProvider is not null)
        {
            return new Dictionary<string, string?>(_environmentProvider(), StringComparer.OrdinalIgnoreCase);
        }

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                map[key] = entry.Value as string;
            }
        }

        return map;
    }

    private sealed class DelegatePluginBootstrapHook(Action<PluginBootstrapContext> configure) : IPluginBootstrapHook
    {
        public void Configure(PluginBootstrapContext context) => configure(context);
    }
}
