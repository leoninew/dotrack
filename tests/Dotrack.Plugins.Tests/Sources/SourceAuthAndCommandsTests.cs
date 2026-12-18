using System.Net;
using System.Text;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Core.Configuration;
using Dotrack.Core.Hosting;
using Dotrack.Plugins.Commands;
using Dotrack.Plugins.Sources;
using Microsoft.Extensions.DependencyInjection;
using NuGet.Configuration;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using Xunit;

namespace Dotrack.Plugins.Tests.Sources;

public sealed class SourceAuthAndCommandsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t08-cmd-{Guid.NewGuid():N}");

    private readonly IHostPaths _paths;
    private readonly IHostMetadata _host;

    public SourceAuthAndCommandsTests()
    {
        Directory.CreateDirectory(_tempRoot);
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTRACK_HOME"] = _tempRoot,
        };
        _paths = HostPathsResolver.Resolve(
            applicationDirectoryName: "dotrack",
            environmentVariablePrefix: "DOTRACK_",
            getEnvironmentVariable: key => env.TryGetValue(key, out var v) ? v : null);
        _host = new TestHostMetadata("Dotrack", "dotrack", "DOTRACK_", "0.1.0");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public async Task AuthenticatedSourceRepositoryFactory_BasicAuth_SetsPackageSourceCredentialAndAuthorizationHeader()
    {
        using var mockHandler = new CapturingHttpMessageHandler();
        var factory = new AuthenticatedSourceRepositoryFactory(
            new SourceCredentialResolver(new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, simulateWindows: false)));
        using var stderr = new StringWriter();

        var source = new PluginSourceEntry
        {
            Name = "corp-basic",
            Url = "https://pkgs.corp.example/v3/index.json",
            AuthType = PluginSourceAuthType.Basic,
            Username = "ci-user",
        };

        var repo = factory.Create(
            source,
            _paths,
            _host,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { ExplicitSecret = "pat-secret-123" },
            innerHttpMessageHandler: mockHandler);

        Assert.NotNull(repo.PackageSource.Credentials);
        Assert.Equal("ci-user", repo.PackageSource.Credentials.Username);
        Assert.Equal("pat-secret-123", repo.PackageSource.Credentials.Password);
        Assert.True(repo.NonInteractive);

        var httpResource = await repo.Repository.GetResourceAsync<HttpHandlerResource>();
        Assert.NotNull(httpResource);

        using var client = new HttpClient(httpResource.MessageHandler, disposeHandler: false);
        using var response = await client.GetAsync(new Uri("https://pkgs.corp.example/v3/index.json"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var captured = Assert.Single(mockHandler.CapturedRequests);
        Assert.NotNull(captured.Headers.Authorization);
        Assert.Equal("Basic", captured.Headers.Authorization.Scheme);
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(captured.Headers.Authorization.Parameter!));
        Assert.Equal("ci-user:pat-secret-123", decoded);
    }

    [Fact]
    public async Task AuthenticatedSourceRepositoryFactory_ApiKey_InjectsDefaultAndCustomHeader()
    {
        var factory = new AuthenticatedSourceRepositoryFactory(
            new SourceCredentialResolver(new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, simulateWindows: false)));
        using var stderr = new StringWriter();

        // 1. Default X-NuGet-ApiKey header
        using (var defaultHandler = new CapturingHttpMessageHandler())
        {
            var source = new PluginSourceEntry
            {
                Name = "corp-apikey",
                Url = "https://feed.corp.example/v3/index.json",
                AuthType = PluginSourceAuthType.ApiKey,
            };

            var repo = factory.Create(
                source,
                _paths,
                _host,
                configuration: null,
                stderr,
                new SourceCredentialResolveOptions { ExplicitSecret = "key-default-456" },
                innerHttpMessageHandler: defaultHandler);

            Assert.Null(repo.PackageSource.Credentials);
            var httpResource = await repo.Repository.GetResourceAsync<HttpHandlerResource>();
            using var client = new HttpClient(httpResource!.MessageHandler, disposeHandler: false);
            using var response = await client.GetAsync(new Uri("https://feed.corp.example/v3/index.json"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var captured = Assert.Single(defaultHandler.CapturedRequests);
            Assert.True(captured.Headers.TryGetValues("X-NuGet-ApiKey", out var values));
            Assert.Equal("key-default-456", Assert.Single(values));
        }

        // 2. Custom header name
        using (var customHandler = new CapturingHttpMessageHandler())
        {
            var source = new PluginSourceEntry
            {
                Name = "corp-custom-apikey",
                Url = "https://feed.corp.example/v3/index.json",
                AuthType = PluginSourceAuthType.ApiKey,
                ApiKeyHeaderName = "X-Corp-Feed-Token",
            };

            var repo = factory.Create(
                source,
                _paths,
                _host,
                configuration: null,
                stderr,
                new SourceCredentialResolveOptions { ExplicitSecret = "key-custom-789" },
                innerHttpMessageHandler: customHandler);

            var httpResource = await repo.Repository.GetResourceAsync<HttpHandlerResource>();
            using var client = new HttpClient(httpResource!.MessageHandler, disposeHandler: false);
            using var response = await client.GetAsync(new Uri("https://feed.corp.example/v3/index.json"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var captured = Assert.Single(customHandler.CapturedRequests);
            Assert.True(captured.Headers.TryGetValues("X-Corp-Feed-Token", out var values));
            Assert.Equal("key-custom-789", Assert.Single(values));
        }
    }

    [Fact]
    public async Task AuthenticatedSourceRepositoryFactory_BearerToken_SetsBearerAuthorizationHeader()
    {
        using var mockHandler = new CapturingHttpMessageHandler();
        var factory = new AuthenticatedSourceRepositoryFactory(
            new SourceCredentialResolver(new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, simulateWindows: false)));
        using var stderr = new StringWriter();

        var source = new PluginSourceEntry
        {
            Name = "corp-bearer",
            Url = "https://feed.corp.example/v3/index.json",
            AuthType = PluginSourceAuthType.Bearer,
        };

        var repo = factory.Create(
            source,
            _paths,
            _host,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { ExplicitSecret = "eyJhbGciOiJSUzI1NiJ9.token" },
            innerHttpMessageHandler: mockHandler);

        Assert.Null(repo.PackageSource.Credentials);
        var httpResource = await repo.Repository.GetResourceAsync<HttpHandlerResource>();
        using var client = new HttpClient(httpResource!.MessageHandler, disposeHandler: false);
        using var response = await client.GetAsync(new Uri("https://feed.corp.example/v3/index.json"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var captured = Assert.Single(mockHandler.CapturedRequests);
        Assert.NotNull(captured.Headers.Authorization);
        Assert.Equal("Bearer", captured.Headers.Authorization.Scheme);
        Assert.Equal("eyJhbGciOiJSUzI1NiJ9.token", captured.Headers.Authorization.Parameter);
    }

    [Fact]
    public void AuthenticatedSourceRepositoryFactory_CredentialService_DefaultsNonInteractive_AndRespectsInteractiveFlag()
    {
        var previousService = HttpHandlerResourceV3.CredentialService;
        try
        {
            var factory = new AuthenticatedSourceRepositoryFactory(
                new SourceCredentialResolver(new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, simulateWindows: false)));
            using var stderr = new StringWriter();
            var source = new PluginSourceEntry
            {
                Name = "corp-cred-svc",
                Url = "https://feed.corp.example/v3/index.json",
            };

            bool? capturedNonInteractiveDefault = null;
            var repoDefault = factory.Create(
                source,
                _paths,
                _host,
                configuration: null,
                stderr,
                credentialServiceFactory: nonInteractive =>
                {
                    capturedNonInteractiveDefault = nonInteractive;
                    return new StubCredentialService();
                });

            Assert.True(repoDefault.NonInteractive);
            _ = HttpHandlerResourceV3.CredentialService!.Value;
            Assert.True(capturedNonInteractiveDefault);

            bool? capturedNonInteractiveOptIn = null;
            var repoInteractive = factory.Create(
                source,
                _paths,
                _host,
                configuration: null,
                stderr,
                new SourceCredentialResolveOptions { Interactive = true },
                credentialServiceFactory: nonInteractive =>
                {
                    capturedNonInteractiveOptIn = nonInteractive;
                    return new StubCredentialService();
                });

            Assert.False(repoInteractive.NonInteractive);
            _ = HttpHandlerResourceV3.CredentialService!.Value;
            Assert.False(capturedNonInteractiveOptIn);
        }
        finally
        {
            HttpHandlerResourceV3.CredentialService = previousService;
        }
    }

    [Fact]
    public async Task SourceCommands_FullLifecycle_TextAndJson_AndNoPluginMode_NeverEchoesSecrets()
    {
        const string stdinSecret = "super-secret-stdin-value-999";
        const string envSecret = "super-secret-env-value-888";
        var keyring = new InMemorySystemKeyring();
        var credStore = new CrossPlatformCredentialStore(keyring, simulateWindows: false);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DOTRACK_HOME"] = _tempRoot,
            ["CORP_PAT_ENV"] = envSecret,
        };

        // 1. Parent 'source' command prints help and returns 0
        var helpResult = await RunHostAsync(["source"], env, credStore);
        Assert.Equal(ExitCodes.Success, helpResult.ExitCode);
        Assert.Contains("add", helpResult.Stdout, StringComparison.OrdinalIgnoreCase);

        // 2. source list --output json under --no-plugin auto-seeds default nuget.org
        var initialList = await RunHostAsync(["--no-plugin", "source", "list", "--output", "json"], env, credStore);
        Assert.Equal(ExitCodes.Success, initialList.ExitCode);
        using (var doc = JsonDocument.Parse(initialList.Stdout))
        {
            var items = doc.RootElement.GetProperty("sources");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal("nuget.org", items[0].GetProperty("name").GetString());
        }

        // 3. source add with --password-stdin
        var addStdin = await RunHostAsync(
            ["source", "add", "corp-stdin", "https://pkgs.corp.example/v3/index.json", "--auth", "basic", "--username", "bot", "--password-stdin", "--output", "json"],
            env,
            credStore,
            stdinText: stdinSecret + "\n");
        Assert.Equal(ExitCodes.Success, addStdin.ExitCode);
        Assert.DoesNotContain(stdinSecret, addStdin.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(stdinSecret, addStdin.Stderr, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(addStdin.Stdout))
        {
            Assert.Equal("corp-stdin", doc.RootElement.GetProperty("name").GetString());
            Assert.Equal("store:corp-stdin", doc.RootElement.GetProperty("secretRef").GetString());
        }

        // Verify sources.json contains ZERO raw secret
        var sourcesJson = File.ReadAllText(PluginSourceStore.GetFilePath(_paths));
        Assert.DoesNotContain(stdinSecret, sourcesJson, StringComparison.Ordinal);

        // 4. Duplicate source add must fail WITHOUT clobbering existing stored credential
        var dupAdd = await RunHostAsync(
            ["source", "add", "corp-stdin", "https://other.corp.example/v3/index.json", "--password-stdin"],
            env,
            credStore,
            stdinText: "other-secret\n");
        Assert.Equal(ExitCodes.RuntimeError, dupAdd.ExitCode);
        Assert.Contains("already exists", dupAdd.Stderr, StringComparison.OrdinalIgnoreCase);
        using (var checkErr = new StringWriter())
        {
            var preserved = credStore.TryLoad(_paths, "corp-stdin", checkErr);
            Assert.NotNull(preserved);
            Assert.Equal(stdinSecret, preserved.Secret);
        }

        // 5. source add with --password-env
        var addEnv = await RunHostAsync(
            ["source", "add", "corp-env", "https://pkgs2.corp.example/v3/index.json", "--auth", "bearer", "--password-env", "CORP_PAT_ENV"],
            env,
            credStore);
        Assert.Equal(ExitCodes.Success, addEnv.ExitCode);
        Assert.DoesNotContain(envSecret, addEnv.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(envSecret, addEnv.Stderr, StringComparison.Ordinal);

        // 6. source add with --secret-ref env:CORP_PAT_ENV
        var addRef = await RunHostAsync(
            ["source", "add", "corp-ref", "https://pkgs3.corp.example/v3/index.json", "--auth", "apikey", "--api-key-header", "X-Feed-Key", "--secret-ref", "env:CORP_PAT_ENV"],
            env,
            credStore);
        Assert.Equal(ExitCodes.Success, addRef.ExitCode);

        // 7. source disable & source enable
        var disableRes = await RunHostAsync(["source", "disable", "corp-ref", "--output", "json"], env, credStore);
        Assert.Equal(ExitCodes.Success, disableRes.ExitCode);
        using (var doc = JsonDocument.Parse(disableRes.Stdout))
        {
            Assert.False(doc.RootElement.GetProperty("enabled").GetBoolean());
        }

        var enableRes = await RunHostAsync(["source", "enable", "corp-ref"], env, credStore);
        Assert.Equal(ExitCodes.Success, enableRes.ExitCode);
        Assert.Contains("Enabled source 'corp-ref'", enableRes.Stdout, StringComparison.Ordinal);

        // 8. source list (text & json) with opt-in --nuget-config
        var nugetConfigPath = Path.Combine(_tempRoot, "extra.nuget.config");
        File.WriteAllText(
            nugetConfigPath,
            """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="legacy-feed" value="https://legacy.corp.example/v3/index.json" />
              </packageSources>
            </configuration>
            """);

        var listText = await RunHostAsync(["source", "list", "--nuget-config", nugetConfigPath], env, credStore);
        Assert.Equal(ExitCodes.Success, listText.ExitCode);
        Assert.Contains("nuget.org", listText.Stdout, StringComparison.Ordinal);
        Assert.Contains("corp-stdin", listText.Stdout, StringComparison.Ordinal);
        Assert.Contains("legacy-feed", listText.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(stdinSecret, listText.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(envSecret, listText.Stdout, StringComparison.Ordinal);

        var listJson = await RunHostAsync(["source", "list", "--nuget-config", nugetConfigPath, "--output", "json"], env, credStore);
        Assert.Equal(ExitCodes.Success, listJson.ExitCode);
        Assert.DoesNotContain(stdinSecret, listJson.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(envSecret, listJson.Stdout, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(listJson.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("nuGetConfigEnabled").GetBoolean());
            Assert.Equal(5, doc.RootElement.GetProperty("sources").GetArrayLength());
        }

        // 9. source remove deletes both source entry and stored credential
        var removeRes = await RunHostAsync(["source", "remove", "corp-stdin", "--output", "json"], env, credStore);
        Assert.Equal(ExitCodes.Success, removeRes.ExitCode);
        using (var doc = JsonDocument.Parse(removeRes.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("removed").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("credentialRemoved").GetBoolean());
        }

        using (var checkErr = new StringWriter())
        {
            Assert.Null(credStore.TryLoad(_paths, "corp-stdin", checkErr));
        }

        // 10. Combining --password-stdin and --password-env returns UsageError (2)
        var usageErr = await RunHostAsync(
            ["source", "add", "bad", "https://bad.example/v3/index.json", "--password-stdin", "--password-env", "CORP_PAT_ENV"],
            env,
            credStore,
            stdinText: "x\n");
        Assert.Equal(ExitCodes.UsageError, usageErr.ExitCode);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunHostAsync(
        string[] args,
        IReadOnlyDictionary<string, string?> env,
        ICredentialStore credStore,
        string? stdinText = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader(stdinText ?? string.Empty);

        string? EnvLookup(string key) => env.TryGetValue(key, out var val) ? val : null;

        var builder = new DotrackHostBuilder()
            .UseApplicationName("Dotrack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            .UseVersion("0.1.0")
            .UseEnvironmentVariables(env)
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .ConfigureServices((services, _) =>
            {
                services.AddSingleton<PluginSourceStore>();
                services.AddSingleton(credStore);
                services.AddSingleton<NuGetConfigSourceReader>();
                services.AddSingleton<SourceCredentialResolver>();
                services.AddSingleton<AuthenticatedSourceRepositoryFactory>();
                services.AddSingleton<ISourceInputProvider>(new TestSourceInputProvider(stdin, EnvLookup));
            })
            .ConfigureCommands(commands =>
            {
                commands.AddCommand<SourceCommand>();
                commands.AddCommand<SourceAddCommand>();
                commands.AddCommand<SourceRemoveCommand>();
                commands.AddCommand<SourceListCommand>();
                commands.AddCommand<SourceEnableCommand>();
                commands.AddCommand<SourceDisableCommand>();
            });

        var exitCode = await builder.RunAsync(args);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private sealed class CapturingHttpMessageHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> CapturedRequests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedRequests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class StubCredentialService : ICredentialService
    {
        public bool HandlesDefaultCredentials => false;

        public Task<ICredentials?> GetCredentialsAsync(
            Uri uri,
            IWebProxy? proxy,
            CredentialRequestType type,
            string message,
            CancellationToken cancellationToken)
            => Task.FromResult<ICredentials?>(null);

        public bool TryGetLastKnownGoodCredentialsFromCache(Uri uri, bool isProxy, out ICredentials? credentials)
        {
            credentials = null;
            return false;
        }
    }

    private sealed class TestSourceInputProvider(TextReader stdin, Func<string, string?> envLookup) : ISourceInputProvider
    {
        public TextReader StandardInput { get; } = stdin;
        public string? GetEnvironmentVariable(string name) => envLookup(name);
    }

    private sealed class InMemorySystemKeyring : ISystemKeyring
    {
        private readonly Dictionary<string, string> _secrets = new(StringComparer.OrdinalIgnoreCase);

        public bool IsAvailable => true;

        public void SetSecret(string serviceName, string accountName, string secretValue)
            => _secrets[$"{serviceName}:{accountName}"] = secretValue;

        public string? TryGetSecret(string serviceName, string accountName)
            => _secrets.TryGetValue($"{serviceName}:{accountName}", out var val) ? val : null;

        public bool DeleteSecret(string serviceName, string accountName)
            => _secrets.Remove($"{serviceName}:{accountName}");
    }

    private sealed class TestHostMetadata(
        string applicationName,
        string commandName,
        string environmentVariablePrefix,
        string version) : IHostMetadata
    {
        public string ApplicationName { get; } = applicationName;
        public string CommandName { get; } = commandName;
        public string EnvironmentVariablePrefix { get; } = environmentVariablePrefix;
        public string Version { get; } = version;
        public HostApiVersion HostApiVersion { get; } = HostApiVersion.Current;
    }
}
