using Dotrack.Abstractions.Host;
using Dotrack.Plugins;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dotrack.Plugins.Tests;

public sealed class PluginRuntimeBoundaryTests
{
    private static readonly string[] ForbiddenReferences =
    [
        "Dotrack.Core",
        "Dotrack.Host",
        "Dotrack.Sdk",
        "System.CommandLine",
    ];

    [Fact]
    public void DotrackPluginsAssembly_MustNotReferenceCoreHostSdkOrParserLibrary()
    {
        var referenced = typeof(IPluginRuntime).Assembly.GetReferencedAssemblies();

        foreach (var reference in referenced)
        {
            var name = reference.Name ?? string.Empty;
            foreach (var forbidden in ForbiddenReferences)
            {
                Assert.False(
                    name.Equals(forbidden, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith($"{forbidden}.", StringComparison.OrdinalIgnoreCase),
                    $"Dotrack.Plugins must not reference '{name}'.");
            }
        }
    }

    [Fact]
    public void NullCommandIndexProvider_ReturnsEmptyIndexAndValidatesPaths()
    {
        Assert.Empty(NullCommandIndexProvider.Instance.GetEntries(new StubHostPaths()));
        Assert.Throws<ArgumentNullException>(() => NullCommandIndexProvider.Instance.GetEntries(null!));
    }

    [Fact]
    public void NullPluginRuntime_RegistersRuntimeContractsAndForwardsIndexEntriesWithoutBuildingDi()
    {
        var customEntries = new[]
        {
            new CommandIndexEntry("deploy", "Acme.Deploy", "Deploy artifacts", ["dep"]),
        };
        var runtime = new NullPluginRuntime(new StubIndexProvider(customEntries));

        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        var registeredPlaceholders = new List<CommandIndexEntry>();
        using var stderr = new StringWriter();

        var initContext = new PluginInitializationContext(
            new StubHostMetadata(),
            new StubHostPaths(),
            config,
            services,
            new PluginHostOptions { Enabled = true, DefaultSourceUrl = "https://pkgs.example.com/v3/index.json" },
            stderr,
            firstCommandToken: "deploy",
            registerPlaceholderCommand: registeredPlaceholders.Add);

        runtime.Initialize(initContext);

        // Verify placeholders were forwarded
        var placeholder = Assert.Single(registeredPlaceholders);
        Assert.Equal("deploy", placeholder.Name);
        Assert.Equal("Acme.Deploy", placeholder.PluginId);
        Assert.Equal(["dep"], placeholder.Aliases);

        // Verify services were registered cleanly
        using var provider = services.BuildServiceProvider();
        Assert.Same(runtime, provider.GetRequiredService<IPluginRuntime>());
        Assert.Same(runtime.CommandIndex, provider.GetRequiredService<ICommandIndexProvider>());
        Assert.Equal("https://pkgs.example.com/v3/index.json", provider.GetRequiredService<PluginHostOptions>().DefaultSourceUrl);
    }

    private sealed class StubIndexProvider(IReadOnlyList<CommandIndexEntry> entries) : ICommandIndexProvider
    {
        public IReadOnlyList<CommandIndexEntry> GetEntries(IHostPaths paths) => entries;
    }

    private sealed class StubHostMetadata : IHostMetadata
    {
        public string ApplicationName => "Dotrack";

        public string CommandName => "dotrack";

        public string EnvironmentVariablePrefix => "DOTRACK_";

        public string Version => "0.1.0";

        public HostApiVersion HostApiVersion => HostApiVersion.Current;
    }

    private sealed class StubHostPaths : IHostPaths
    {
        public string HomeDirectory => "/tmp/dotrack-plugins-test";

        public string ConfigDirectory => "/tmp/dotrack-plugins-test/config";

        public string DataDirectory => "/tmp/dotrack-plugins-test/data";

        public string CacheDirectory => "/tmp/dotrack-plugins-test/cache";

        public string PluginsDirectory => "/tmp/dotrack-plugins-test/data/plugins";
    }
}
