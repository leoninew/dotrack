using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Abstractions.Security;
using Dotrack.Core.Hosting;
using Dotrack.Plugins;
using Dotrack.Plugins.Commands;
using Dotrack.Plugins.Diagnostics;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Loading;
using Dotrack.Plugins.NuGet;
using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Scaffolding;
using Dotrack.Plugins.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Host;

/// <summary>
/// Testable application coordinator for the official <c>dotrack</c> CLI global tool.
/// </summary>
public static class DotrackApplication
{
    /// <summary>
    /// Creates a configured <see cref="DotrackHostBuilder"/> for the official <c>dotrack</c> host
    /// with built-in <c>plugin</c> and <c>source</c> management commands registered unconditionally
    /// (available even under <c>--no-plugin</c>) and <see cref="IPluginRuntime"/> wired through <see cref="IPluginBootstrapHook"/>.
    /// </summary>
    public static DotrackHostBuilder CreateHostBuilder(
        IPluginRuntime? pluginRuntime = null,
        PluginHostOptions? pluginOptions = null,
        TextWriter? standardOutput = null,
        TextWriter? standardError = null,
        IReadOnlyDictionary<string, string?>? environmentVariables = null,
        TextReader? standardInput = null,
        ICommandStreams? standardStreams = null,
        ISecretStore? secretStore = null)
    {
        var options = pluginOptions ?? new PluginHostOptions
        {
            BundledPluginsDirectory = Path.Combine(AppContext.BaseDirectory, "bundled-plugins"),
        };
        var bundledPluginsDirectory = string.IsNullOrWhiteSpace(options.BundledPluginsDirectory)
            ? null
            : options.BundledPluginsDirectory.Trim();
        var bundledDefaultsDirectory = pluginOptions is null
            ? Path.Combine(AppContext.BaseDirectory, "defaults")
            : null;

        var registryStore = new PluginRegistryStore();
        var localPluginManager = new LocalPluginManager(
            registryStore,
            bundledPluginsDirectory: bundledPluginsDirectory);
        var sourceStore = new PluginSourceStore();
        var credentialStore = new CrossPlatformCredentialStore();
        var nuGetConfigReader = new NuGetConfigSourceReader();
        var credentialResolver = new SourceCredentialResolver(credentialStore, nuGetConfigReader);
        var repositoryFactory = new AuthenticatedSourceRepositoryFactory(credentialResolver);
        var nuGetPluginClient = new NuGetPluginClient(sourceStore, nuGetConfigReader, repositoryFactory);
        var remotePluginManager = new RemotePluginManager(localPluginManager, nuGetPluginClient);
        var pluginScaffolder = new PluginScaffolder();
        var doctorChecks = DoctorRunner.CreateDefaultChecks(
            OsFilePermissionProvider.Instance,
            sourceStore,
            nuGetConfigReader,
            repositoryFactory,
            registryStore,
            bundledPluginsDirectory,
            bundledDefaultsDirectory);
        var doctorRunner = new DoctorRunner(doctorChecks);
        var sourceInputProvider = environmentVariables is not null
            ? new EnvironmentDictionarySourceInputProvider(environmentVariables)
            : (ISourceInputProvider)ConsoleSourceInputProvider.Instance;
        var runtime = pluginRuntime ?? new IsolatedPluginRuntime(
            registryStore,
            bundledPluginsDirectory: bundledPluginsDirectory);

        var builder = new DotrackHostBuilder()
            .UseApplicationName("Dotrack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            // Built-in plugin & source management services and commands are registered unconditionally
            // so `dotrack --no-plugin plugin list/uninstall` and `dotrack --no-plugin source list` always work.
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton(registryStore);
                services.AddSingleton(localPluginManager);
                services.AddSingleton(sourceStore);
                services.AddSingleton<ICredentialStore>(credentialStore);
                services.AddSingleton(nuGetConfigReader);
                services.AddSingleton(credentialResolver);
                services.AddSingleton(repositoryFactory);
                services.AddSingleton(nuGetPluginClient);
                services.AddSingleton(remotePluginManager);
                services.AddSingleton(pluginScaffolder);
                services.AddSingleton(doctorRunner);
                services.AddSingleton(sourceInputProvider);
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
            .AddPluginBootstrapHook(new PluginRuntimeBootstrapHook(runtime, options));

        if (standardOutput is not null)
        {
            builder.UseStandardOutput(standardOutput);
        }

        if (standardError is not null)
        {
            builder.UseStandardError(standardError);
        }

        if (standardInput is not null)
        {
            builder.UseStandardInput(standardInput);
        }

        if (standardStreams is not null)
        {
            builder.UseStandardStreams(standardStreams);
        }

        if (secretStore is not null)
        {
            builder.UseSecretStore(secretStore);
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
        Action<DotrackHostBuilder>? configureBuilder = null,
        CancellationToken cancellationToken = default,
        TextReader? standardInput = null,
        ICommandStreams? standardStreams = null,
        ISecretStore? secretStore = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        var builder = CreateHostBuilder(
            pluginRuntime,
            pluginOptions,
            standardOutput,
            standardError,
            environmentVariables,
            standardInput,
            standardStreams,
            secretStore);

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

    private sealed class EnvironmentDictionarySourceInputProvider(
        IReadOnlyDictionary<string, string?> environmentVariables) : ISourceInputProvider
    {
        public TextReader StandardInput => Console.In;

        public string? GetEnvironmentVariable(string name)
            => environmentVariables.TryGetValue(name, out var value) ? value : null;
    }
}
