using DotRack.Abstractions.Host;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.Plugins;

/// <summary>
/// Context passed to <see cref="IPluginRuntime.Initialize"/> prior to single-pass DI container construction.
/// Uses only <c>DotRack.Abstractions</c> and shared <c>Microsoft.Extensions.*</c> contracts to preserve
/// the architecture dependency boundary (no reverse reference to <c>DotRack.Core</c>).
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
        Action<CommandIndexEntry> registerPlaceholderCommand)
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
}
