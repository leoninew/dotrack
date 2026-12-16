using DotRack.Abstractions.Host;
using DotRack.Core.Configuration;
using DotRack.Plugins.Sources;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DotRack.Plugins.Tests.Sources;

public sealed class PluginSourceStoreAndCredentialsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t08-sources-{Guid.NewGuid():N}");

    private readonly IHostPaths _paths;
    private readonly IHostMetadata _host;

    public PluginSourceStoreAndCredentialsTests()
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
        _host = new TestHostMetadata("DotRack", "dotrack", "DOTRACK_", "0.1.0");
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
                // Best-effort temp cleanup.
            }
        }
    }

    [Fact]
    public void FirstLoad_AutoSeedsDefaultNuGetOrg_AndAtomicWriteLeavesNoTempFiles()
    {
        var store = new PluginSourceStore();
        var filePath = PluginSourceStore.GetFilePath(_paths);
        Assert.False(File.Exists(filePath));

        var doc = store.Load(_paths);

        Assert.True(File.Exists(filePath));
        var nugetOrg = Assert.Single(doc.Sources);
        Assert.Equal(PluginSourceStore.DefaultNuGetOrgName, nugetOrg.Name);
        Assert.Equal(PluginSourceStore.DefaultNuGetOrgUrl, nugetOrg.Url);
        Assert.True(nugetOrg.Enabled);
        Assert.Equal(3, nugetOrg.ProtocolVersion);
        Assert.Equal(PluginSourceAuthType.None, nugetOrg.AuthType);

        var tempFiles = Directory.GetFiles(_paths.ConfigDirectory, "*.tmp");
        Assert.Empty(tempFiles);
    }

    [Fact]
    public void DefaultNuGetOrg_CanBeDisabledAndRemoved_WithoutReseeding()
    {
        var store = new PluginSourceStore();

        var disabled = store.SetEnabled(_paths, "nuget.org", enabled: false);
        Assert.False(disabled.Enabled);
        Assert.False(Assert.Single(store.List(_paths)).Enabled);

        store.Remove(_paths, "nuget.org");

        // Reloading after deletion must NOT re-seed nuget.org because sources.json exists.
        var remaining = store.List(_paths);
        Assert.Empty(remaining);
    }

    [Fact]
    public void SourcesJson_RejectsRawSecretsInSecretRef_AndNeverPersistsPlaintext()
    {
        var store = new PluginSourceStore();
        const string rawSecret = "ghp_SUPER_SECRET_RAW_TOKEN_987654321";

        var ex = Assert.Throws<SourceOperationException>(() =>
            store.Add(_paths, new PluginSourceEntry
            {
                Name = "corp",
                Url = "https://pkgs.corp.example/v3/index.json",
                AuthType = PluginSourceAuthType.Basic,
                Username = "ci-bot",
                SecretRef = rawSecret,
            }));

        Assert.Contains("plaintext secrets are forbidden", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(rawSecret, ex.Message, StringComparison.Ordinal);

        // Safe env: reference is accepted and file contains zero secret payload.
        store.Add(_paths, new PluginSourceEntry
        {
            Name = "corp",
            Url = "https://pkgs.corp.example/v3/index.json",
            AuthType = PluginSourceAuthType.Basic,
            Username = "ci-bot",
            SecretRef = "env:CORP_NUGET_PAT",
        });

        var fileContent = File.ReadAllText(PluginSourceStore.GetFilePath(_paths));
        Assert.Contains("env:CORP_NUGET_PAT", fileContent, StringComparison.Ordinal);
        Assert.DoesNotContain(rawSecret, fileContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("corp-feed.v3", "CORP_FEED_V3")]
    [InlineData("nuget.org", "NUGET_ORG")]
    [InlineData("my private/feed", "MY_PRIVATE_FEED")]
    public void NormalizeNameForEnv_ConvertsNonAlphanumericToUnderscore(string input, string expected)
    {
        Assert.Equal(expected, PluginSourceStore.NormalizeNameForEnv(input));
    }

    [Fact]
    public void CredentialResolver_EnforcesStrictFiveLevelPrecedence()
    {
        // Prepare Level 5: opt-in nuget.config
        var nugetConfigPath = Path.Combine(_tempRoot, "nuget.config");
        File.WriteAllText(
            nugetConfigPath,
            """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="corp-feed" value="https://pkgs.corp.example/v3/index.json" />
              </packageSources>
              <packageSourceCredentials>
                <corp-feed>
                  <add key="Username" value="l5-user" />
                  <add key="ClearTextPassword" value="level5-nuget-config-secret" />
                </corp-feed>
              </packageSourceCredentials>
            </configuration>
            """);

        // Prepare Level 4: ICredentialStore (mock keyring)
        var keyring = new InMemorySystemKeyring(isAvailable: true);
        var credStore = new CrossPlatformCredentialStore(keyring, simulateWindows: false);
        using var stderr = new StringWriter();
        credStore.Save(
            _paths,
            "corp-feed",
            new StoredCredential("l4-user", "level4-store-secret", PluginSourceAuthType.Basic),
            allowClearTextFallback: false,
            stderr);

        var source = new PluginSourceEntry
        {
            Name = "corp-feed",
            Url = "https://pkgs.corp.example/v3/index.json",
            AuthType = PluginSourceAuthType.Basic,
            Username = "source-user",
            SecretRef = "env:CUSTOM_CORP_PAT",
        };

        var resolver = new SourceCredentialResolver(credStore, new NuGetConfigSourceReader());
        var customHost = new TestHostMetadata("AcmeCli", "acme", "ACME_", "1.0.0");

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ACME_SOURCE_CORP_FEED_USERNAME"] = "l2-user",
            ["ACME_SOURCE_CORP_FEED_PASSWORD"] = "level2-env-secret",
            ["NuGetPackageSourceCredentials_corp-feed"] = "Username=nuget-env-user;Password=level2-nuget-env-secret",
            ["CUSTOM_CORP_PAT"] = "level3-secretref-secret",
        };
        string? EnvLookup(string key) => env.TryGetValue(key, out var val) ? val : null;

        // Level 1 wins over 2, 3, 4, 5
        var level1 = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions
            {
                ExplicitSecret = "level1-cli-secret",
                ExplicitSecretProvenance = "CommandLine(--password-stdin)",
                NuGetConfigPath = nugetConfigPath,
            },
            EnvLookup);
        Assert.NotNull(level1);
        Assert.Equal("level1-cli-secret", level1.Secret);
        Assert.Equal("CommandLine(--password-stdin)", level1.Provenance);
        Assert.DoesNotContain("level1-cli-secret", level1.ToString(), StringComparison.Ordinal);

        // Level 2 (DotRack convention env with white-label prefix ACME_) wins over NuGet env, 3, 4, 5
        var level2 = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { NuGetConfigPath = nugetConfigPath },
            EnvLookup);
        Assert.NotNull(level2);
        Assert.Equal("l2-user", level2.Username);
        Assert.Equal("level2-env-secret", level2.Secret);
        Assert.Equal("Environment(ACME_SOURCE_CORP_FEED_PASSWORD)", level2.Provenance);

        // Level 2b: NuGetPackageSourceCredentials_<Name> wins over 3, 4, 5
        env.Remove("ACME_SOURCE_CORP_FEED_PASSWORD");
        var level2NuGetEnv = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { NuGetConfigPath = nugetConfigPath },
            EnvLookup);
        Assert.NotNull(level2NuGetEnv);
        Assert.Equal("nuget-env-user", level2NuGetEnv.Username);
        Assert.Equal("level2-nuget-env-secret", level2NuGetEnv.Secret);

        // Level 3: sources.json secretRef ("env:CUSTOM_CORP_PAT") wins over 4, 5
        env.Remove("NuGetPackageSourceCredentials_corp-feed");
        var level3 = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { NuGetConfigPath = nugetConfigPath },
            EnvLookup);
        Assert.NotNull(level3);
        Assert.Equal("level3-secretref-secret", level3.Secret);
        Assert.Equal("SecretRef(env:CUSTOM_CORP_PAT)", level3.Provenance);

        // Level 4: ICredentialStore wins over 5
        env.Remove("CUSTOM_CORP_PAT");
        var level4 = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { NuGetConfigPath = nugetConfigPath },
            EnvLookup);
        Assert.NotNull(level4);
        Assert.Equal("l4-user", level4.Username);
        Assert.Equal("level4-store-secret", level4.Secret);
        Assert.Equal("CredentialStore", level4.Provenance);

        // Level 5: opt-in nuget.config fallback when store has no entry
        Assert.True(credStore.Remove(_paths, "corp-feed"));
        var level5 = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions { NuGetConfigPath = nugetConfigPath },
            EnvLookup);
        Assert.NotNull(level5);
        Assert.Equal("l5-user", level5.Username);
        Assert.Equal("level5-nuget-config-secret", level5.Secret);
        Assert.Equal("NuGetConfig", level5.Provenance);

        // Without opt-in nuget.config, returns null (anonymous)
        var anonymous = resolver.Resolve(
            source,
            _paths,
            customHost,
            configuration: null,
            stderr,
            new SourceCredentialResolveOptions(),
            EnvLookup);
        Assert.Null(anonymous);
    }

    [Fact]
    public void CredentialResolver_SupportsEnvTokenAndApiKeyWithCustomHeader()
    {
        var resolver = new SourceCredentialResolver(new CrossPlatformCredentialStore(UnavailableSystemKeyring.Instance, simulateWindows: false));
        using var stderr = new StringWriter();
        var source = new PluginSourceEntry
        {
            Name = "nexus-corp",
            Url = "https://nexus.corp.example/v3/index.json",
        };

        // TOKEN -> Bearer
        var bearer = resolver.Resolve(
            source,
            _paths,
            _host,
            configuration: null,
            stderr,
            getEnvironmentVariable: k => k == "DOTRACK_SOURCE_NEXUS_CORP_TOKEN" ? "jwt-bearer-xyz" : null);
        Assert.NotNull(bearer);
        Assert.Equal(PluginSourceAuthType.Bearer, bearer.AuthType);
        Assert.Equal("jwt-bearer-xyz", bearer.Secret);

        // API_KEY + custom header
        var apiKey = resolver.Resolve(
            source,
            _paths,
            _host,
            configuration: null,
            stderr,
            getEnvironmentVariable: k => k switch
            {
                "DOTRACK_SOURCE_NEXUS_CORP_API_KEY" => "api-key-999",
                "DOTRACK_SOURCE_NEXUS_CORP_API_KEY_HEADER" => "X-Custom-Feed-Key",
                _ => null,
            });
        Assert.NotNull(apiKey);
        Assert.Equal(PluginSourceAuthType.ApiKey, apiKey.AuthType);
        Assert.Equal("api-key-999", apiKey.Secret);
        Assert.Equal("X-Custom-Feed-Key", apiKey.ApiKeyHeaderName);
    }

    [Fact]
    public void CredentialStore_WindowsDpapi_ProtectsAndUnprotects_WithZeroPlaintextInFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const string secret = "dpapi-protected-secret-value-!@#";
        var store = new CrossPlatformCredentialStore(simulateWindows: true);
        using var stderr = new StringWriter();

        store.Save(
            _paths,
            "corp-dpapi",
            new StoredCredential("win-user", secret, PluginSourceAuthType.Basic),
            allowClearTextFallback: false,
            stderr);

        var credFilePath = CrossPlatformCredentialStore.GetFilePath(_paths);
        Assert.True(File.Exists(credFilePath));

        var rawFile = File.ReadAllText(credFilePath);
        Assert.Contains("\"protection\": \"dpapi\"", rawFile, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secret, rawFile, StringComparison.Ordinal);

        var loaded = store.TryLoad(_paths, "corp-dpapi", stderr);
        Assert.NotNull(loaded);
        Assert.Equal("win-user", loaded.Username);
        Assert.Equal(secret, loaded.Secret);
        Assert.Equal(PluginSourceAuthType.Basic, loaded.AuthType);
        Assert.Equal(string.Empty, stderr.ToString());
    }

    [Fact]
    public void CredentialStore_MockSystemKeyring_RoundTripsWithoutTouchingDisk()
    {
        var keyring = new InMemorySystemKeyring(isAvailable: true);
        var store = new CrossPlatformCredentialStore(keyring, simulateWindows: false);
        using var stderr = new StringWriter();

        store.Save(
            _paths,
            "mac-feed",
            new StoredCredential("mac-user", "keychain-secret-123", PluginSourceAuthType.Bearer),
            allowClearTextFallback: false,
            stderr);

        Assert.False(File.Exists(CrossPlatformCredentialStore.GetFilePath(_paths)));

        var loaded = store.TryLoad(_paths, "mac-feed", stderr);
        Assert.NotNull(loaded);
        Assert.Equal("keychain-secret-123", loaded.Secret);
        Assert.Equal(PluginSourceAuthType.Bearer, loaded.AuthType);

        Assert.True(store.Remove(_paths, "mac-feed"));
        Assert.Null(store.TryLoad(_paths, "mac-feed", stderr));
    }

    [Fact]
    public void CredentialStore_HeadlessWithoutClearTextFlag_RefusesAndGuidesToEnv()
    {
        var store = new CrossPlatformCredentialStore(
            UnavailableSystemKeyring.Instance,
            new FakePosixFilePermissionProvider(),
            simulateWindows: false);
        using var stderr = new StringWriter();

        var ex = Assert.Throws<SourceOperationException>(() =>
            store.Save(
                _paths,
                "ci-feed",
                new StoredCredential("ci", "ci-secret", PluginSourceAuthType.Basic),
                allowClearTextFallback: false,
                stderr));

        Assert.Contains("env:", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--store-password-in-clear-text", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ci-secret", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(CrossPlatformCredentialStore.GetFilePath(_paths)));
    }

    [Fact]
    public void CredentialStore_HeadlessWithClearTextFlag_EnforcesPosix0600_AndWarnsOnStderrWhenBroad()
    {
        var permissions = new FakePosixFilePermissionProvider();
        var store = new CrossPlatformCredentialStore(
            UnavailableSystemKeyring.Instance,
            permissions,
            simulateWindows: false);
        using var stderr = new StringWriter();

        store.Save(
            _paths,
            "headless-feed",
            new StoredCredential("ci", "headless-secret-val", PluginSourceAuthType.ApiKey, "X-Api-Key"),
            allowClearTextFallback: true,
            stderr);

        var credFilePath = CrossPlatformCredentialStore.GetFilePath(_paths);
        Assert.True(File.Exists(credFilePath));
        Assert.Contains(credFilePath, permissions.RestrictedPaths);

        // Tight mode (0600): no warning on stderr
        permissions.ReportOverlyPermissive = false;
        var cleanLoad = store.TryLoad(_paths, "headless-feed", stderr);
        Assert.NotNull(cleanLoad);
        Assert.Equal("headless-secret-val", cleanLoad.Secret);
        Assert.Equal("X-Api-Key", cleanLoad.ApiKeyHeaderName);
        Assert.Equal(string.Empty, stderr.ToString());

        // Overly broad mode (0644): warns on stderr with chmod 600 guidance and never leaks secret
        permissions.ReportOverlyPermissive = true;
        permissions.OverlyPermissiveDescription = "0644";
        var broadLoad = store.TryLoad(_paths, "headless-feed", stderr);
        Assert.NotNull(broadLoad);
        var warning = stderr.ToString();
        Assert.Contains("0644", warning, StringComparison.Ordinal);
        Assert.Contains("chmod 600", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("headless-secret-val", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void NuGetConfigReader_DisabledByDefault_AndEnabledByFlagEnvOrConfig_ExpandsPercentEnvVars()
    {
        var workDir = Path.Combine(_tempRoot, "workspace");
        Directory.CreateDirectory(workDir);
        var nugetConfigPath = Path.Combine(workDir, "nuget.config");
        File.WriteAllText(
            nugetConfigPath,
            """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="corp-env" value="https://%CORP_HOST%/v3/index.json" />
                <add key="nuget-env-only" value="https://feed2.corp.example/v3/index.json" />
              </packageSources>
              <packageSourceCredentials>
                <corp-env>
                  <add key="Username" value="%CORP_USER%" />
                  <add key="ClearTextPassword" value="%CORP_PASS%" />
                </corp-env>
              </packageSourceCredentials>
            </configuration>
            """);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["CORP_HOST"] = "pkgs.internal.example",
            ["CORP_USER"] = "svc-reader",
            ["CORP_PASS"] = "expanded-secret-42",
            ["NuGetPackageSourceCredentials_nuget-env-only"] = "Username=env2-user;Password=env2-pass=with=equals",
        };
        string? EnvLookup(string key) => env.TryGetValue(key, out var val) ? val : null;

        var reader = new NuGetConfigSourceReader();

        // 1. Disabled by default
        var disabled = reader.LoadIfEnabled(_host, configuration: null, explicitNuGetConfigPath: null, EnvLookup, workDir);
        Assert.False(disabled.IsEnabled);
        Assert.Empty(disabled.Sources);

        // 2. Enabled via --nuget-config <path>
        var byFlag = reader.LoadIfEnabled(_host, configuration: null, explicitNuGetConfigPath: nugetConfigPath, EnvLookup, workDir);
        Assert.True(byFlag.IsEnabled);
        Assert.Equal(2, byFlag.Sources.Count);
        var corpSource = Assert.Single(byFlag.Sources, s => s.Name == "corp-env");
        Assert.Equal("https://pkgs.internal.example/v3/index.json", corpSource.Url);
        Assert.Equal("svc-reader", corpSource.Username);
        Assert.Equal("expanded-secret-42", byFlag.Credentials["corp-env"].Secret);
        Assert.Equal("env2-user", byFlag.Credentials["nuget-env-only"].Username);
        Assert.Equal("env2-pass=with=equals", byFlag.Credentials["nuget-env-only"].Secret);

        // 3. Enabled via DOTRACK_NUGET_CONFIG env var
        env["DOTRACK_NUGET_CONFIG"] = nugetConfigPath;
        var byEnv = reader.LoadIfEnabled(_host, configuration: null, explicitNuGetConfigPath: null, EnvLookup, workDir);
        Assert.True(byEnv.IsEnabled);
        Assert.Equal(2, byEnv.Sources.Count);

        // 4. Enabled via plugins:useNuGetConfig=true configuration key
        env.Remove("DOTRACK_NUGET_CONFIG");
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["plugins:useNuGetConfig"] = "true",
            })
            .Build();
        var byConfig = reader.LoadIfEnabled(_host, cfg, explicitNuGetConfigPath: null, EnvLookup, workDir);
        Assert.True(byConfig.IsEnabled);
        Assert.Contains(byConfig.Sources, s => s.Name == "corp-env");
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

    private sealed class InMemorySystemKeyring(bool isAvailable) : ISystemKeyring
    {
        private readonly Dictionary<string, string> _secrets = new(StringComparer.OrdinalIgnoreCase);

        public bool IsAvailable { get; } = isAvailable;

        public void SetSecret(string serviceName, string accountName, string secretValue)
            => _secrets[$"{serviceName}:{accountName}"] = secretValue;

        public string? TryGetSecret(string serviceName, string accountName)
            => _secrets.TryGetValue($"{serviceName}:{accountName}", out var val) ? val : null;

        public bool DeleteSecret(string serviceName, string accountName)
            => _secrets.Remove($"{serviceName}:{accountName}");
    }

    private sealed class FakePosixFilePermissionProvider : IFilePermissionProvider
    {
        public bool SupportsPosixModes => true;
        public List<string> RestrictedPaths { get; } = [];
        public bool ReportOverlyPermissive { get; set; }
        public string? OverlyPermissiveDescription { get; set; }

        public void SetOwnerReadWriteOnly(string filePath)
        {
            RestrictedPaths.Add(filePath);
        }

        public bool HasOverlyPermissiveMode(string filePath, out string? modeDescription)
        {
            modeDescription = ReportOverlyPermissive ? OverlyPermissiveDescription : null;
            return ReportOverlyPermissive;
        }
    }
}
