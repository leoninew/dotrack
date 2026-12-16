using DotRack.Core.Hosting;
using DotRack.Plugins.Commands;
using DotRack.Plugins.Installation;
using DotRack.Plugins.Loading;
using DotRack.Plugins.NuGet;
using DotRack.Plugins.Registry;
using DotRack.Plugins.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.Plugins.Tests.NuGet;

internal static class NuGetHostTestHarness
{
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string homeDir,
        string[] args,
        IReadOnlyDictionary<string, string?>? extraEnv = null,
        string? stdinText = null,
        ICredentialStore? credentialStore = null)
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTRACK_HOME"] = homeDir,
        };
        if (extraEnv is not null)
        {
            foreach (var kvp in extraEnv)
            {
                env[kvp.Key] = kvp.Value;
            }
        }

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader(stdinText ?? string.Empty);

        string? EnvLookup(string key) => env.TryGetValue(key, out var val) ? val : null;

        var registryStore = new PluginRegistryStore();
        var localManager = new LocalPluginManager(registryStore);
        var sourceStore = new PluginSourceStore();
        var credStore = credentialStore ?? new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, simulateWindows: false);
        var nuGetConfigReader = new NuGetConfigSourceReader();
        var credentialResolver = new SourceCredentialResolver(credStore, nuGetConfigReader);
        var repoFactory = new AuthenticatedSourceRepositoryFactory(credentialResolver);
        var nuGetClient = new NuGetPluginClient(sourceStore, nuGetConfigReader, repoFactory);
        var remoteManager = new RemotePluginManager(localManager, nuGetClient);
        var inputProvider = new TestInputProvider(stdin, EnvLookup);

        var builder = new DotRackHostBuilder()
            .UseApplicationName("DotRack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            .UseVersion("0.1.0")
            .UseEnvironmentVariables(env)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton(registryStore);
                services.AddSingleton(localManager);
                services.AddSingleton(sourceStore);
                services.AddSingleton<ICredentialStore>(credStore);
                services.AddSingleton(nuGetConfigReader);
                services.AddSingleton(credentialResolver);
                services.AddSingleton(repoFactory);
                services.AddSingleton(nuGetClient);
                services.AddSingleton(remoteManager);
                services.AddSingleton<ISourceInputProvider>(inputProvider);
            })
            .ConfigureCommands(commands =>
            {
                commands
                    .AddCommand<PluginCommand>()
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
            });

        var exitCode = await builder.RunAsync(args).ConfigureAwait(false);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class TestInputProvider(TextReader stdin, Func<string, string?> envLookup) : ISourceInputProvider
    {
        public TextReader StandardInput { get; } = stdin;

        public string? GetEnvironmentVariable(string name) => envLookup(name);
    }
}
