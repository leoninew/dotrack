using System.Collections;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Abstractions.Output;
using Dotrack.Abstractions.Security;
using Dotrack.Core.Commands;
using Dotrack.Core.Completion;
using Dotrack.Core.Configuration;
using Dotrack.Core.Execution;
using Dotrack.Core.Hosting.Commands;
using Dotrack.Core.Output;
using Dotrack.Core.Parsing;
using Dotrack.Core.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dotrack.Core.Hosting;

/// <summary>
/// Reusable host bootstrapper for both the official <c>dotrack</c> global tool and custom white-label CLIs.
/// Orchestrates Stage 0 early parsing, platform path resolution, 5-layer configuration, optional plugin hooks
/// (bypassed under <c>--no-plugin</c>), single-pass DI container construction, stderr-only logging, and command execution.
/// </summary>
public sealed class DotrackHostBuilder
{
    private readonly Dictionary<string, string> _defaultConfig = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action<IServiceCollection, IConfiguration>> _serviceConfigurators = [];
    private readonly List<Action<CommandRegistry>> _commandConfigurators = [];
    private readonly List<IPluginBootstrapHook> _pluginHooks = [];

    private string _applicationName = "Dotrack";
    private string _commandName = "dotrack";
    private string _environmentVariablePrefix = "DOTRACK_";
    private string? _version;
    private string? _explicitHomeDirectory;
    private string? _bundledDefaultsDirectory = Path.Combine(AppContext.BaseDirectory, "defaults");
    private HostPlatform? _platformOverride;
    private Func<IDictionary<string, string?>>? _environmentProvider;
    private Func<Environment.SpecialFolder, string>? _specialFolderProvider;
    private TextWriter _standardOutput = Console.Out;
    private TextWriter _standardError = Console.Error;
    private TextReader? _standardInput;
    private ICommandStreams? _standardStreams;
    private ISecretStore? _secretStore;
    private bool _hasCustomOutputOrError;
    private bool _includeBuiltInCommands = true;

    /// <summary>Sets the display application name (default: <c>"Dotrack"</c>).</summary>
    public DotrackHostBuilder UseApplicationName(string applicationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        _applicationName = applicationName.Trim();
        return this;
    }

    /// <summary>Sets the CLI command and platform directory name (default: <c>"dotrack"</c>).</summary>
    public DotrackHostBuilder UseCommandName(string commandName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        _commandName = commandName.Trim();
        return this;
    }

    /// <summary>Sets the environment variable prefix (default: <c>"DOTRACK_"</c>).</summary>
    public DotrackHostBuilder UseEnvironmentVariablePrefix(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        var trimmed = prefix.Trim();
        _environmentVariablePrefix = trimmed.EndsWith('_') ? trimmed : $"{trimmed}_";
        return this;
    }

    /// <summary>Sets the host semantic version string.</summary>
    public DotrackHostBuilder UseVersion(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        _version = version.Trim();
        return this;
    }

    /// <summary>Sets an explicit home directory override (highest path precedence).</summary>
    public DotrackHostBuilder UseHomeDirectory(string homeDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        _explicitHomeDirectory = homeDirectory.Trim();
        return this;
    }

    /// <summary>
    /// Sets the optional directory containing a bundled <c>config.json</c> loaded as the <c>BundledDefault</c> layer
    /// (above <c>Default</c> and below user <c>BaseConfig</c>). Pass <see langword="null"/> or whitespace to disable.
    /// Defaults to <c>Path.Combine(AppContext.BaseDirectory, "defaults")</c>.
    /// </summary>
    public DotrackHostBuilder UseBundledDefaultsDirectory(string? directory)
    {
        _bundledDefaultsDirectory = string.IsNullOrWhiteSpace(directory) ? null : directory.Trim();
        return this;
    }

    /// <summary>Overrides OS platform detection for deterministic path resolution and testing.</summary>
    public DotrackHostBuilder UsePlatform(HostPlatform platform)
    {
        _platformOverride = platform;
        return this;
    }

    /// <summary>Injects an isolated environment variable provider (avoids touching process environment in tests).</summary>
    public DotrackHostBuilder UseEnvironmentVariables(Func<IDictionary<string, string?>> environmentProvider)
    {
        ArgumentNullException.ThrowIfNull(environmentProvider);
        _environmentProvider = environmentProvider;
        return this;
    }

    /// <summary>Injects a static dictionary of environment variables for isolated execution or testing.</summary>
    public DotrackHostBuilder UseEnvironmentVariables(IReadOnlyDictionary<string, string?> environmentVariables)
    {
        ArgumentNullException.ThrowIfNull(environmentVariables);
        _environmentProvider = () => new Dictionary<string, string?>(environmentVariables, StringComparer.OrdinalIgnoreCase);
        return this;
    }

    /// <summary>Injects a custom special folder resolver for isolated path tests.</summary>
    public DotrackHostBuilder UseSpecialFolders(Func<Environment.SpecialFolder, string> specialFolderProvider)
    {
        ArgumentNullException.ThrowIfNull(specialFolderProvider);
        _specialFolderProvider = specialFolderProvider;
        return this;
    }

    /// <summary>Sets the standard output writer reserved for business results and help text.</summary>
    public DotrackHostBuilder UseStandardOutput(TextWriter standardOutput)
    {
        ArgumentNullException.ThrowIfNull(standardOutput);
        _standardOutput = standardOutput;
        _hasCustomOutputOrError = true;
        return this;
    }

    /// <summary>Sets the standard error writer reserved for logs, diagnostics, warnings, and errors.</summary>
    public DotrackHostBuilder UseStandardError(TextWriter standardError)
    {
        ArgumentNullException.ThrowIfNull(standardError);
        _standardError = standardError;
        _hasCustomOutputOrError = true;
        return this;
    }

    /// <summary>Sets an injectable standard input text reader (avoids touching process <see cref="Console.In"/>).</summary>
    public DotrackHostBuilder UseStandardInput(TextReader standardInput)
    {
        ArgumentNullException.ThrowIfNull(standardInput);
        _standardInput = standardInput;
        return this;
    }

    /// <summary>Sets an injectable <see cref="ICommandStreams"/> implementation for text and raw binary streams.</summary>
    public DotrackHostBuilder UseStandardStreams(ICommandStreams streams)
    {
        ArgumentNullException.ThrowIfNull(streams);
        _standardStreams = streams;
        return this;
    }

    /// <summary>Sets a custom <see cref="ISecretStore"/> implementation for scoped secret persistence.</summary>
    public DotrackHostBuilder UseSecretStore(ISecretStore secretStore)
    {
        ArgumentNullException.ThrowIfNull(secretStore);
        _secretStore = secretStore;
        return this;
    }

    /// <summary>Registers a default configuration key-value pair in Layer 1 (<c>Default</c>).</summary>
    public DotrackHostBuilder UseDefaultConfiguration(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _defaultConfig[key] = value;
        return this;
    }

    /// <summary>Registers multiple default configuration entries in Layer 1 (<c>Default</c>).</summary>
    public DotrackHostBuilder UseDefaultConfiguration(IReadOnlyDictionary<string, string> defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        foreach (var (key, value) in defaults)
        {
            _defaultConfig[key] = value;
        }

        return this;
    }

    /// <summary>Registers additional dependency injection services with access to the merged <see cref="IConfiguration"/>.</summary>
    public DotrackHostBuilder ConfigureServices(Action<IServiceCollection, IConfiguration> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceConfigurators.Add(configure);
        return this;
    }

    /// <summary>Configures the host <see cref="CommandRegistry"/>.</summary>
    public DotrackHostBuilder ConfigureCommands(Action<CommandRegistry> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _commandConfigurators.Add(configure);
        return this;
    }

    /// <summary>Registers a declarative command type directly on the host.</summary>
    public DotrackHostBuilder AddCommand<TCommand>()
        where TCommand : class, ICommand
    {
        _commandConfigurators.Add(static registry => registry.AddCommand<TCommand>());
        return this;
    }

    /// <summary>Registers a programmatic command directly on the host.</summary>
    public DotrackHostBuilder AddCommand(string name, Action<ICommandBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        _commandConfigurators.Add(registry => registry.AddCommand(name, configure));
        return this;
    }

    /// <summary>Registers a plugin bootstrap hook that is automatically skipped under <c>--no-plugin</c>.</summary>
    public DotrackHostBuilder AddPluginBootstrapHook(IPluginBootstrapHook hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        _pluginHooks.Add(hook);
        return this;
    }

    /// <summary>Registers a delegate plugin bootstrap hook that is automatically skipped under <c>--no-plugin</c>.</summary>
    public DotrackHostBuilder AddPluginBootstrapHook(Action<PluginBootstrapContext> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _pluginHooks.Add(new DelegatePluginBootstrapHook(configure));
        return this;
    }

    /// <summary>Disables registration of built-in <c>version</c> and <c>config</c> commands.</summary>
    public DotrackHostBuilder DisableBuiltInCommands()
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
        // For `doctor`, tolerate corrupt config.json / profile JSON by falling back to Defaults + Env + CLI
        // so `doctor` can still emit structured text|json diagnostics and return exit code 1.
        var isDoctorCommand = string.Equals(stage0.FirstCommandToken, "doctor", StringComparison.OrdinalIgnoreCase);
        LayeredConfigurationSnapshot configSnapshot;
        try
        {
            configSnapshot = LayeredConfigurationLoader.Load(
                paths,
                stage0,
                metadata.EnvironmentVariablePrefix,
                _defaultConfig,
                () => envMap,
                _bundledDefaultsDirectory);
        }
        catch (CommandUsageException ex)
        {
            _standardError.WriteLine($"Error [{metadata.CommandName}]: {ex.Message}");
            return ExitCodes.UsageError;
        }
        catch (ConfigurationFileException ex)
        {
            if (!isDoctorCommand)
            {
                _standardError.WriteLine($"Error [{metadata.CommandName}]: {ex.Message}");
                return ExitCodes.RuntimeError;
            }

            configSnapshot = BuildDoctorFallbackConfigurationSnapshot(
                paths,
                stage0,
                metadata.EnvironmentVariablePrefix,
                _defaultConfig,
                envMap,
                _bundledDefaultsDirectory);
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

        var configuredLogLevel = LogLevel.Warning;
        if (configSnapshot.TryGet(LayeredConfigurationLoader.LoggingLevelKey, out var logLevelEntry) &&
            logLevelEntry is not null &&
            !string.IsNullOrWhiteSpace(logLevelEntry.Value))
        {
            if (TryParseLogLevel(logLevelEntry.Value, out var parsedLogLevel))
            {
                configuredLogLevel = parsedLogLevel;
            }
            else if (!isDoctorCommand)
            {
                _standardError.WriteLine(
                    $"Error [{metadata.CommandName} ({LayeredConfigurationLoader.LoggingLevelKey})]: Invalid log level '{logLevelEntry.Value}'. Expected one of: Trace, Debug, Information, Warning, Error, Critical, None.");
                return ExitCodes.UsageError;
            }
        }

        // Resolve injectable streams & secret store before building DI container.
        var commandStreams = ResolveEffectiveStreams();
        var secretStore = _secretStore ?? new CrossPlatformSecretStore(paths, _standardError);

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
        services.AddSingleton(commandStreams);
        services.AddSingleton(secretStore);
        services.AddSingleton(new CompletionEngine(
            commands,
            includeHostGlobalOptions: true,
            enableRootVersionOption: _includeBuiltInCommands));

        // Route all ILogger output strictly to stderr so stdout remains clean for text|json results.
        // --verbose guarantees at least Debug while preserving an explicitly configured Trace level.
        var minLogLevel = effectiveVerbose && configuredLogLevel > LogLevel.Debug
            ? LogLevel.Debug
            : configuredLogLevel;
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

        // Plugin bootstrap hooks: completely skipped when Stage 0 detects --no-plugin / <PREFIX>NO_PLUGIN=1|true,
        // or when running `doctor` (read-only diagnostics must never activate plugin ALCs or fail on corrupt indexes).
        if (!stage0.NoPlugin && !isDoctorCommand && _pluginHooks.Count > 0)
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
            Streams = commandStreams,
            Secrets = secretStore,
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

    private ICommandStreams ResolveEffectiveStreams()
    {
        if (_standardStreams is not null)
        {
            return _standardStreams;
        }

        if (_standardInput is not null ||
            _hasCustomOutputOrError ||
            !ReferenceEquals(_standardOutput, Console.Out) ||
            !ReferenceEquals(_standardError, Console.Error))
        {
            return new InjectedCommandStreams(
                standardInput: _standardInput,
                fallbackOutputWriter: _standardOutput,
                fallbackErrorWriter: _standardError);
        }

        return ConsoleCommandStreams.Instance;
    }

    private static bool TryParseLogLevel(string raw, out LogLevel level)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || int.TryParse(trimmed, out _))
        {
            level = default;
            return false;
        }

        if (Enum.TryParse<LogLevel>(trimmed, ignoreCase: true, out var parsed) &&
            Enum.IsDefined(parsed))
        {
            level = parsed;
            return true;
        }

        level = default;
        return false;
    }

    private static LayeredConfigurationSnapshot BuildDoctorFallbackConfigurationSnapshot(
        ResolvedHostPaths paths,
        Stage0ParseResult stage0,
        string environmentVariablePrefix,
        IReadOnlyDictionary<string, string> defaults,
        IDictionary<string, string?> envMap,
        string? bundledDefaultsDirectory)
    {
        var prefix = environmentVariablePrefix.EndsWith('_')
            ? environmentVariablePrefix
            : $"{environmentVariablePrefix}_";

        var entries = new Dictionary<string, ConfigEntry>(StringComparer.OrdinalIgnoreCase);

        static void Set(Dictionary<string, ConfigEntry> map, string key, string value, string source)
            => map[key] = new ConfigEntry(key, value, source);

        Set(entries, LayeredConfigurationLoader.OutputFormatKey, "text", "Default");
        Set(entries, LayeredConfigurationLoader.ActiveProfileKey, LayeredConfigurationLoader.DefaultProfileName, "Default");

        foreach (var (rawKey, value) in defaults)
        {
            var normalized = ConfigKeyNormalizer.NormalizeKey(rawKey);
            Set(entries, normalized, value, "Default");
        }

        string? bundledActiveProfile = null;
        if (!string.IsNullOrWhiteSpace(bundledDefaultsDirectory))
        {
            try
            {
                var bundledPath = Path.Combine(bundledDefaultsDirectory, LayeredConfigurationLoader.BundledConfigFileName);
                var bundledValues = JsonConfigFileStore.LoadFlattened(bundledPath);
                foreach (var (key, value) in bundledValues)
                {
                    Set(entries, key, value, LayeredConfigurationLoader.BundledDefaultSource);
                }

                if (bundledValues.TryGetValue(LayeredConfigurationLoader.ActiveProfileKey, out var bap) &&
                    !string.IsNullOrWhiteSpace(bap))
                {
                    bundledActiveProfile = bap.Trim();
                }
            }
            catch (Exception ex) when (ex is ConfigurationFileException or IOException or UnauthorizedAccessException)
            {
                // Ignore corrupt bundled defaults in doctor fallback mode.
            }
        }

        // Apply environment variables (<PREFIX>*, mapping "__" to ":")
        foreach (var kvp in envMap
            .Where(kvp =>
                kvp.Value is not null &&
                kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.Length > prefix.Length)
            .OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
        {
            var suffix = kvp.Key[prefix.Length..];
            if (string.IsNullOrWhiteSpace(suffix))
            {
                continue;
            }

            if (string.Equals(suffix, "HOME", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(suffix, "NO_PLUGIN", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(suffix, "PROFILE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(suffix, "OUTPUT", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(suffix, "OUTPUT_FORMAT", StringComparison.OrdinalIgnoreCase))
            {
                Set(entries, LayeredConfigurationLoader.OutputFormatKey, kvp.Value!, $"Environment:{kvp.Key}");
                continue;
            }

            if (string.Equals(suffix, "VERBOSE", StringComparison.OrdinalIgnoreCase))
            {
                Set(entries, LayeredConfigurationLoader.VerboseKey, kvp.Value!, $"Environment:{kvp.Key}");
                continue;
            }

            var mappedKey = suffix.Replace("__", ":", StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(mappedKey))
            {
                Set(entries, mappedKey, kvp.Value!, $"Environment:{kvp.Key}");
            }
        }

        var activeProfile = LayeredConfigurationLoader.DefaultProfileName;
        var activeProfileSource = "Default";
        var profileEnvName = $"{prefix}PROFILE";
        var matchedProfileEnv = envMap.FirstOrDefault(kvp =>
            string.Equals(kvp.Key, profileEnvName, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(kvp.Value));

        if (!string.IsNullOrWhiteSpace(stage0.Profile) && stage0.HasCliProfile)
        {
            activeProfile = stage0.Profile.Trim();
            activeProfileSource = "CommandLine";
        }
        else if (!string.IsNullOrWhiteSpace(matchedProfileEnv.Value))
        {
            activeProfile = matchedProfileEnv.Value.Trim();
            activeProfileSource = $"Environment:{matchedProfileEnv.Key}";
        }
        else if (TryReadBaseActiveProfile(paths, out var baseActiveProfile))
        {
            activeProfile = baseActiveProfile;
            activeProfileSource = "BaseConfig";
        }
        else if (!string.IsNullOrWhiteSpace(bundledActiveProfile))
        {
            activeProfile = bundledActiveProfile;
            activeProfileSource = LayeredConfigurationLoader.BundledDefaultSource;
        }

        Set(entries, LayeredConfigurationLoader.ActiveProfileKey, activeProfile, activeProfileSource);

        if (stage0.HasCliOutputFormat && stage0.OutputFormat.HasValue)
        {
            var formatValue = stage0.OutputFormat.Value == OutputFormat.Json ? "json" : "text";
            Set(entries, LayeredConfigurationLoader.OutputFormatKey, formatValue, "CommandLine");
        }

        if (stage0.HasCliVerbose)
        {
            Set(entries, LayeredConfigurationLoader.VerboseKey, stage0.IsVerbose ? "true" : "false", "CommandLine");
        }

        var configurationRoot = new ConfigurationBuilder()
            .AddInMemoryCollection(entries.Values.Select(static e => new KeyValuePair<string, string?>(e.Key, e.Value)))
            .Build();

        return new LayeredConfigurationSnapshot(
            activeProfile,
            activeProfileSource,
            entries,
            configurationRoot);
    }

    private static bool TryReadBaseActiveProfile(ResolvedHostPaths paths, out string activeProfile)
    {
        try
        {
            var basePath = Path.Combine(paths.ConfigDirectory, "config.json");
            if (File.Exists(basePath))
            {
                var baseEntries = JsonConfigFileStore.LoadFlattened(basePath);
                if (baseEntries.TryGetValue(LayeredConfigurationLoader.ActiveProfileKey, out var value) &&
                    !string.IsNullOrWhiteSpace(value))
                {
                    activeProfile = value.Trim();
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is ConfigurationFileException or IOException or UnauthorizedAccessException)
        {
            // Base config itself is unreadable/corrupt; ConfigurationDoctorCheck will report it.
        }

        activeProfile = string.Empty;
        return false;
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
            .AddCommand<ConfigPathCommand>()
            .AddCommand<CompletionCommand>()
            .AddCommand<CompletionSuggestCommand>()
            .AddCommand<HiddenCompleteCommand>();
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
