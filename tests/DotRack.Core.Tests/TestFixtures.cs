using DotRack.Abstractions.Host;
using DotRack.Core.Execution;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.Core.Tests;

internal static class TestFixtures
{
    public static CommandInvocationOptions CreateInvocationOptions(
        StringWriter stdout,
        StringWriter stderr,
        Action<IServiceCollection>? configureServices = null,
        Dictionary<string, string?>? environmentVariables = null,
        Dictionary<string, string?>? configValues = null,
        string envPrefix = "DOTRACK_")
    {
        var services = new ServiceCollection();
        configureServices?.Invoke(services);
        var provider = services.BuildServiceProvider();

        var configBuilder = new ConfigurationBuilder();
        if (configValues is not null)
        {
            configBuilder.AddInMemoryCollection(configValues);
        }

        var env = environmentVariables ?? new Dictionary<string, string?>(StringComparer.Ordinal);

        return new CommandInvocationOptions
        {
            Services = provider,
            Configuration = configBuilder.Build(),
            Host = new FakeHostMetadata(envPrefix),
            Paths = new FakeHostPaths(),
            StandardOutput = stdout,
            StandardError = stderr,
            GetEnvironmentVariable = key => env.TryGetValue(key, out var val) ? val : null,
        };
    }

    private sealed class FakeHostMetadata(string envPrefix) : IHostMetadata
    {
        public string ApplicationName => "DotRack";

        public string CommandName => "dotrack";

        public string EnvironmentVariablePrefix => envPrefix;

        public string Version => "0.1.0";

        public HostApiVersion HostApiVersion => HostApiVersion.Current;
    }

    private sealed class FakeHostPaths : IHostPaths
    {
        public string HomeDirectory => "/tmp/dotrack-test";

        public string ConfigDirectory => "/tmp/dotrack-test/config";

        public string DataDirectory => "/tmp/dotrack-test/data";

        public string CacheDirectory => "/tmp/dotrack-test/cache";

        public string PluginsDirectory => "/tmp/dotrack-test/data/plugins";
    }
}
