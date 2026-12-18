using Dotrack.Abstractions.Host;
using Dotrack.Abstractions.Plugins;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Plugins;

/// <summary>
/// Context passed to <see cref="IPluginRuntime.Initialize"/> prior to single-pass DI container construction.
/// Uses only <c>Dotrack.Abstractions</c> and shared <c>Microsoft.Extensions.*</c> contracts to preserve
/// the architecture dependency boundary (no reverse reference to <c>Dotrack.Core</c>).
/// </summary>
public sealed class PluginInitializationContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginInitializationContext"/> class.
    /// </summary>
    public PluginInitializationContext(
        IHostMetadata host,
        IHostPaths paths,
        IConfiguration configuration,
        IServiceCollection services,
        PluginHostOptions options,
        TextWriter standardError,
        string? firstCommandToken,
        Action<CommandIndexEntry> registerPlaceholderCommand,
        IPluginBuilder? pluginBuilder = null,
        Action<string>? removePlaceholderCommand = null,
        Action<CommandIndexEntry, string>? registerDegradedCommand = null,
        Action? commitPluginRegistration = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(standardError);
        ArgumentNullException.ThrowIfNull(registerPlaceholderCommand);

        Host = host;
        Paths = paths;
        Configuration = configuration;
        Services = services;
        Options = options;
        StandardError = standardError;
        FirstCommandToken = firstCommandToken;
        RegisterPlaceholderCommand = registerPlaceholderCommand;
        PluginBuilder = pluginBuilder;
        RemovePlaceholderCommand = removePlaceholderCommand;
        RegisterDegradedCommand = registerDegradedCommand;
        CommitPluginRegistration = commitPluginRegistration;
    }

    /// <summary>Gets the host metadata.</summary>
    public IHostMetadata Host { get; }

    /// <summary>Gets the resolved host paths.</summary>
    public IHostPaths Paths { get; }

    /// <summary>Gets the merged layered configuration.</summary>
    public IConfiguration Configuration { get; }

    /// <summary>Gets the service collection being assembled for single-pass DI container construction.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Gets the plugin host options.</summary>
    public PluginHostOptions Options { get; }

    /// <summary>Gets the standard error writer for plugin diagnostics.</summary>
    public TextWriter StandardError { get; }

    /// <summary>Gets the first non-option command token extracted during Stage 0 early parsing, if any.</summary>
    public string? FirstCommandToken { get; }

    /// <summary>Gets a callback registering a Stage 1 lightweight placeholder command on the host.</summary>
    public Action<CommandIndexEntry> RegisterPlaceholderCommand { get; }

    /// <summary>Gets the host <see cref="IPluginBuilder"/> used during Stage 2 single-plugin activation.</summary>
    public IPluginBuilder? PluginBuilder { get; }

    /// <summary>Gets a callback removing a previously registered Stage 1 placeholder command by primary name.</summary>
    public Action<string>? RemovePlaceholderCommand { get; }

    /// <summary>
    /// Gets a callback registering a degraded diagnostic command that reports the failure reason to <c>stderr</c>
    /// and exits with <c>ExitCodes.RuntimeError</c> (<c>1</c>).
    /// </summary>
    public Action<CommandIndexEntry, string>? RegisterDegradedCommand { get; }

    /// <summary>
    /// Gets an optional transactional commit callback invoked after <see cref="IDotrackPlugin.Configure"/> succeeds,
    /// ensuring partial registrations from a throwing plugin never pollute host services or command trees.
    /// </summary>
    public Action? CommitPluginRegistration { get; }
}
