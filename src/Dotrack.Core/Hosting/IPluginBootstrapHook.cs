using Dotrack.Abstractions.Host;
using Dotrack.Core.Commands;
using Dotrack.Core.Configuration;
using Dotrack.Core.Parsing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Core.Hosting;

/// <summary>
/// Extension hook invoked during host startup to integrate plugin runtime services, Stage 1 command indexes,
/// and Stage 2 on-demand activation before the single DI container is built.
/// Completely bypassed when Stage 0 detects <c>--no-plugin</c> or <c>&lt;PREFIX&gt;_NO_PLUGIN=1|true</c>.
/// </summary>
public interface IPluginBootstrapHook
{
    /// <summary>
    /// Configures plugin runtime services and commands for the current invocation.
    /// Implementations must not call <c>BuildServiceProvider()</c>.
    /// </summary>
    /// <param name="context">The bootstrap context.</param>
    void Configure(PluginBootstrapContext context);
}

/// <summary>
/// Context passed to <see cref="IPluginBootstrapHook.Configure"/> prior to single-pass DI container construction.
/// </summary>
public sealed class PluginBootstrapContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginBootstrapContext"/> class.
    /// </summary>
    public PluginBootstrapContext(
        Stage0ParseResult stage0,
        IHostMetadata host,
        ResolvedHostPaths paths,
        IConfiguration configuration,
        IServiceCollection services,
        CommandRegistry commands,
        TextWriter standardError)
    {
        ArgumentNullException.ThrowIfNull(stage0);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(standardError);

        Stage0 = stage0;
        Host = host;
        Paths = paths;
        Configuration = configuration;
        Services = services;
        Commands = commands;
        StandardError = standardError;
    }

    /// <summary>Gets the Stage 0 early parse result.</summary>
    public Stage0ParseResult Stage0 { get; }

    /// <summary>Gets the host metadata.</summary>
    public IHostMetadata Host { get; }

    /// <summary>Gets the resolved host paths.</summary>
    public ResolvedHostPaths Paths { get; }

    /// <summary>Gets the merged 5-layer configuration.</summary>
    public IConfiguration Configuration { get; }

    /// <summary>Gets the service collection being assembled for the single final container build.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Gets the command registry used to register built-in or plugin commands and placeholders.</summary>
    public CommandRegistry Commands { get; }

    /// <summary>Gets the standard error writer for diagnostic messages.</summary>
    public TextWriter StandardError { get; }
}
