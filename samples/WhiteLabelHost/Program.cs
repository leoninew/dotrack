using DotRack.Abstractions.Commands;
using DotRack.Core.Hosting;
using DotRack.Plugins;
using DotRack.Plugins.Commands;
using DotRack.Plugins.Diagnostics;
using DotRack.Plugins.Installation;
using DotRack.Plugins.Loading;
using DotRack.Plugins.NuGet;
using DotRack.Plugins.Registry;
using DotRack.Plugins.Scaffolding;
using DotRack.Plugins.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace Acme.WhiteLabelHost;

/// <summary>
/// Minimal white-label CLI host demonstrating how an external application embeds <c>DotRack.Core</c>
/// and <c>DotRack.Plugins</c> under its own brand (<c>AcmeCli</c> / <c>acme</c> / <c>ACME_</c>).
/// </summary>
public static class Program
{
    /// <summary>Application entry point propagating standard DotRack exit codes (0/1/2/130).</summary>
    public static async Task<int> Main(string[] args)
    {
        var registryStore = new PluginRegistryStore();
        var localManager = new LocalPluginManager(registryStore);
        var sourceStore = new PluginSourceStore();
        var credStore = new CrossPlatformCredentialStore();
        var nuGetConfigReader = new NuGetConfigSourceReader();
        var credResolver = new SourceCredentialResolver(credStore, nuGetConfigReader);
        var repoFactory = new AuthenticatedSourceRepositoryFactory(credResolver);
        var nuGetClient = new NuGetPluginClient(sourceStore, nuGetConfigReader, repoFactory);
        var remoteManager = new RemotePluginManager(localManager, nuGetClient);
        var scaffolder = new PluginScaffolder();
        var doctorRunner = new DoctorRunner(DoctorRunner.CreateDefaultChecks(
            OsFilePermissionProvider.Instance,
            sourceStore,
            nuGetConfigReader,
            repoFactory,
            registryStore));
        var runtime = new IsolatedPluginRuntime(registryStore);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var builder = new DotRackHostBuilder()
            .UseApplicationName("AcmeCli")
            .UseCommandName("acme")
            .UseEnvironmentVariablePrefix("ACME_")
            .UseVersion("1.0.0")
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton(registryStore);
                services.AddSingleton(localManager);
                services.AddSingleton(sourceStore);
                services.AddSingleton<ICredentialStore>(credStore);
                services.AddSingleton(nuGetConfigReader);
                services.AddSingleton(credResolver);
                services.AddSingleton(repoFactory);
                services.AddSingleton(nuGetClient);
                services.AddSingleton(remoteManager);
                services.AddSingleton(scaffolder);
                services.AddSingleton(doctorRunner);
                services.AddSingleton<ISourceInputProvider>(ConsoleSourceInputProvider.Instance);
            })
            .ConfigureCommands(commands =>
            {
                commands
                    .AddCommand<DoctorCommand>()
                    .AddCommand<PluginCommand>()
                    .AddCommand<PluginInitCommand>()
                    .AddCommand<PluginInstallCommand>()
                    .AddCommand<PluginUpgradeCommand>()
                    .AddCommand<PluginLinkCommand>()
                    .AddCommand<PluginUnlinkCommand>()
                    .AddCommand<PluginListCommand>()
                    .AddCommand<PluginInfoCommand>()
                    .AddCommand<PluginEnableCommand>()
                    .AddCommand<PluginDisableCommand>()
                    .AddCommand<PluginUninstallCommand>()
                    .AddCommand<SourceCommand>()
                    .AddCommand<SourceAddCommand>()
                    .AddCommand<SourceRemoveCommand>()
                    .AddCommand<SourceListCommand>()
                    .AddCommand<SourceEnableCommand>()
                    .AddCommand<SourceDisableCommand>();
            })
            .AddPluginBootstrapHook(ctx =>
            {
                var pluginBuilder = new CorePluginBuilder(
                    ctx.Configuration,
                    ctx.Services,
                    ctx.Host,
                    ctx.Paths,
                    ctx.Commands,
                    deferCommit: true);

                runtime.Initialize(new PluginInitializationContext(
                    ctx.Host,
                    ctx.Paths,
                    ctx.Configuration,
                    ctx.Services,
                    new PluginHostOptions(),
                    ctx.StandardError,
                    ctx.Stage0.FirstCommandToken,
                    registerPlaceholderCommand: entry => ctx.Commands.AddPlaceholderCommand(
                        entry.Name,
                        entry.Description,
                        entry.Aliases,
                        entry.PluginId),
                    pluginBuilder: pluginBuilder,
                    removePlaceholderCommand: name => ctx.Commands.RemovePlaceholderCommand(name),
                    registerDegradedCommand: (entry, diagnostic) =>
                    {
                        ctx.Commands.AddCommand(entry.Name, cmd => cmd
                            .WithDescription($"[degraded] {entry.Description ?? entry.PluginId}")
                            .WithAllowUnmatchedTokens()
                            .WithHandler((cmdCtx, _) =>
                            {
                                cmdCtx.Output.WriteError(diagnostic);
                                return Task.FromResult(ExitCodes.RuntimeError);
                            }));
                    },
                    commitPluginRegistration: pluginBuilder.Commit));
            });

        try
        {
            return await builder.RunAsync(args, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }
}
