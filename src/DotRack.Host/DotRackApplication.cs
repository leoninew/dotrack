using DotRack.Abstractions.Commands;
using DotRack.Core.Hosting;
using DotRack.Plugins;
using DotRack.Plugins.Commands;
using DotRack.Plugins.Installation;
using DotRack.Plugins.Loading;
using DotRack.Plugins.Registry;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.Host;

/// <summary>
/// Testable application coordinator for the official <c>dotrack</c> CLI global tool.
/// </summary>
public static class DotRackApplication
{
    /// <summary>
    /// Creates a configured <see cref="DotRackHostBuilder"/> for the official <c>dotrack</c> host
    /// with built-in <c>plugin</c> management commands registered unconditionally (available even under <c>--no-plugin</c>)
    /// and <see cref="IPluginRuntime"/> wired through <see cref="IPluginBootstrapHook"/>.
    /// </summary>
    public static DotRackHostBuilder CreateHostBuilder(
        IPluginRuntime? pluginRuntime = null,
        PluginHostOptions? pluginOptions = null,
        TextWriter? standardOutput = null,
        TextWriter? standardError = null,
        IReadOnlyDictionary<string, string?>? environmentVariables = null)
    {
        var registryStore = new PluginRegistryStore();
        var localPluginManager = new LocalPluginManager(registryStore);
        var runtime = pluginRuntime ?? new IsolatedPluginRuntime(registryStore);
        var options = pluginOptions ?? new PluginHostOptions();

        var builder = new DotRackHostBuilder()
            .UseApplicationName("DotRack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            // Built-in plugin management services & commands are registered unconditionally
            // so `dotrack --no-plugin plugin list/uninstall` always works for recovery.
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton(registryStore);
                services.AddSingleton(localPluginManager);
            })
            .ConfigureCommands(commands =>
            {
                commands
                    .AddCommand<PluginCommand>()
                    .AddCommand<PluginInstallCommand>()
                    .AddCommand<PluginLinkCommand>()
                    .AddCommand<PluginUnlinkCommand>()
                    .AddCommand<PluginListCommand>()
                    .AddCommand<PluginInfoCommand>()
                    .AddCommand<PluginEnableCommand>()
                    .AddCommand<PluginDisableCommand>()
                    .AddCommand<PluginUninstallCommand>();
            })
            .AddPluginBootstrapHook(new PluginRuntimeBootstrapHook(runtime, options));

        if (standardOutput is not null)
        {
            builder.UseStandardOutput(standardOutput);
        }

        if (standardError is not null)
        {
            builder.UseStandardError(standardError);
        }

        if (environmentVariables is not null)
        {
            builder.UseEnvironmentVariables(environmentVariables);
        }

        return builder;
    }

    /// <summary>
    /// Executes the <c>dotrack</c> CLI application and propagates exact <see cref="ExitCodes"/>.
    /// </summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        IPluginRuntime? pluginRuntime = null,
        PluginHostOptions? pluginOptions = null,
        TextWriter? standardOutput = null,
        TextWriter? standardError = null,
        IReadOnlyDictionary<string, string?>? environmentVariables = null,
        Action<DotRackHostBuilder>? configureBuilder = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        var builder = CreateHostBuilder(
            pluginRuntime,
            pluginOptions,
            standardOutput,
            standardError,
            environmentVariables);

        configureBuilder?.Invoke(builder);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await builder.RunAsync(args, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }
}
