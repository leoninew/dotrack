using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Abstractions.Security;
using Dotrack.Core.Hosting;
using Dotrack.Core.Security;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dotrack.Core.Tests.Security;

public sealed class CrossPlatformSecretStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly TestHostPaths _paths;

    public CrossPlatformSecretStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dotrack-secrets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _paths = new TestHostPaths(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    [InlineData(".hidden")]
    [InlineData("-leading-dash")]
    public void ValidateScope_InvalidOrTraversalScope_ThrowsArgumentException(string invalidScope)
    {
        Assert.Throws<ArgumentException>(() => CrossPlatformSecretStore.ValidateScope(invalidScope));
    }

    [Fact]
    public void GetScopeFilePath_PhysicallyIsolatesFromNuGetCredentialsAndOtherScopes()
    {
        var mirrorPath = CrossPlatformSecretStore.GetScopeFilePath(_paths, "Dotrack.Plugin.Mirror");
        var otherPath = CrossPlatformSecretStore.GetScopeFilePath(_paths, "other-plugin");
        var nugetCredsPath = Path.Combine(_paths.ConfigDirectory, "credentials.json");

        Assert.NotEqual(mirrorPath, otherPath);
        Assert.NotEqual(mirrorPath, nugetCredsPath);
        Assert.Contains($"{Path.DirectorySeparatorChar}secrets{Path.DirectorySeparatorChar}", mirrorPath, StringComparison.Ordinal);
        Assert.EndsWith("dotrack.plugin.mirror.json", mirrorPath, StringComparison.Ordinal);
    }

    [Fact]
    public void NonWindows_HeadlessWithoutFallback_RefusesPlaintextAndCreatesNoFile()
    {
        using var stderr = new StringWriter();
        var store = new CrossPlatformSecretStore(
            _paths,
            stderr,
            keyring: UnavailableSecretKeyring.Instance,
            permissions: new FakePermissionProvider(supportsPosix: true),
            simulateWindows: false);

        var ex = Assert.Throws<SecretStoreException>(() => store.SetSecret("dotrack.mirror", "token", "super-secret"));
        Assert.Contains("AllowClearTextFallback", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(CrossPlatformSecretStore.GetScopeFilePath(_paths, "dotrack.mirror")));
    }

    [Fact]
    public void NonWindows_HeadlessWithFallback_Enforces0600AndWarnsWhenOverlyPermissive()
    {
        using var stderr = new StringWriter();
        var permissions = new FakePermissionProvider(supportsPosix: true);
        var store = new CrossPlatformSecretStore(
            _paths,
            stderr,
            keyring: UnavailableSecretKeyring.Instance,
            permissions: permissions,
            simulateWindows: false);

        store.SetSecret("dotrack.mirror", "caller-token", "tok_12345", new SecretStoreOptions { AllowClearTextFallback = true });
        store.SetSecret("dotrack.mirror", "agent-secret", "sec_67890", new SecretStoreOptions { AllowClearTextFallback = true });
        store.SetSecret("other.plugin", "api-key", "other_key", new SecretStoreOptions { AllowClearTextFallback = true });

        var scopePath = CrossPlatformSecretStore.GetScopeFilePath(_paths, "dotrack.mirror");
        Assert.True(File.Exists(scopePath));
        Assert.Contains(scopePath, permissions.RestrictedPaths);

        // Verify scope isolation and sorted key listing.
        Assert.Equal(["agent-secret", "caller-token"], store.ListKeys("dotrack.mirror"));
        Assert.Equal(["api-key"], store.ListKeys("other.plugin"));
        Assert.Equal("tok_12345", store.TryGetSecret("dotrack.mirror", "caller-token"));
        Assert.Null(store.TryGetSecret("dotrack.mirror", "api-key"));
        Assert.Empty(stderr.ToString());

        // Simulate overly permissive file mode -> stderr warning on read.
        permissions.OverlyPermissiveMode = "0644";
        Assert.Equal("tok_12345", store.TryGetSecret("dotrack.mirror", "caller-token"));
        Assert.Contains("0644", stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains("chmod 600", stderr.ToString(), StringComparison.Ordinal);

        // Delete removes only the specified key.
        Assert.True(store.DeleteSecret("dotrack.mirror", "caller-token"));
        Assert.False(store.DeleteSecret("dotrack.mirror", "caller-token"));
        Assert.Null(store.TryGetSecret("dotrack.mirror", "caller-token"));
        Assert.Equal(["agent-secret"], store.ListKeys("dotrack.mirror"));
    }

    [Fact]
    public void NonWindows_WithAvailableKeyring_UsesKeyringWithoutCreatingSecretFile()
    {
        using var stderr = new StringWriter();
        var keyring = new FakeSecretKeyring();
        var store = new CrossPlatformSecretStore(
            _paths,
            stderr,
            keyring: keyring,
            permissions: new FakePermissionProvider(supportsPosix: true),
            simulateWindows: false);

        store.SetSecret("dotrack.mirror", "device-key", "ed25519-priv-key");

        Assert.False(File.Exists(CrossPlatformSecretStore.GetScopeFilePath(_paths, "dotrack.mirror")));
        Assert.Equal("ed25519-priv-key", store.TryGetSecret("dotrack.mirror", "device-key"));
        Assert.Equal(["device-key"], store.ListKeys("dotrack.mirror"));
        Assert.True(store.DeleteSecret("dotrack.mirror", "device-key"));
        Assert.Null(store.TryGetSecret("dotrack.mirror", "device-key"));
    }

    [Fact]
    public void NonWindows_WithAvailableKeyring_IsolatesDistinctConfigDirectories()
    {
        var homeA = Path.Combine(_tempDir, "home-a");
        var homeB = Path.Combine(_tempDir, "home-b");
        Directory.CreateDirectory(homeA);
        Directory.CreateDirectory(homeB);

        var pathsA = new TestHostPaths(homeA);
        var pathsB = new TestHostPaths(homeB);
        var keyring = new FakeSecretKeyring();
        var permissions = new FakePermissionProvider(supportsPosix: true);
        using var stderrA = new StringWriter();
        using var stderrB = new StringWriter();

        var storeA = new CrossPlatformSecretStore(pathsA, stderrA, keyring, permissions, simulateWindows: false);
        var storeB = new CrossPlatformSecretStore(pathsB, stderrB, keyring, permissions, simulateWindows: false);

        var serviceA = storeA.GetKeyringServiceName("dotrack.mirror");
        var serviceB = storeB.GetKeyringServiceName("dotrack.mirror");
        Assert.NotEqual(serviceA, serviceB);
        Assert.Matches(@"^Dotrack\.Secrets\.[0-9a-f]{16}\.dotrack\.mirror$", serviceA);
        Assert.Matches(@"^Dotrack\.Secrets\.[0-9a-f]{16}\.dotrack\.mirror$", serviceB);

        storeA.SetSecret("dotrack.mirror", "device-private-key", "seed-home-a");
        storeA.SetSecret("dotrack.mirror", "only-in-a", "extra-a");
        storeB.SetSecret("dotrack.mirror", "device-private-key", "seed-home-b");

        Assert.Equal("seed-home-a", storeA.TryGetSecret("dotrack.mirror", "device-private-key"));
        Assert.Equal("seed-home-b", storeB.TryGetSecret("dotrack.mirror", "device-private-key"));
        Assert.Equal(["device-private-key", "only-in-a"], storeA.ListKeys("dotrack.mirror"));
        Assert.Equal(["device-private-key"], storeB.ListKeys("dotrack.mirror"));

        Assert.True(storeA.DeleteSecret("dotrack.mirror", "device-private-key"));
        Assert.Null(storeA.TryGetSecret("dotrack.mirror", "device-private-key"));
        Assert.Equal("seed-home-b", storeB.TryGetSecret("dotrack.mirror", "device-private-key"));
    }

    [Fact]
    public void NonWindows_WithAvailableKeyring_LegacyFallbackAppliesOnlyToDefaultConfigDirectoryWithoutDotrackHome()
    {
        var defaultRoot = Path.Combine(_tempDir, "default-home");
        var customRoot = Path.Combine(_tempDir, "custom-home");
        var defaultPaths = new TestHostPaths(defaultRoot);
        var customPaths = new TestHostPaths(customRoot);

        const string legacyService = "Dotrack.Secrets.dotrack.mirror";
        var keyring = new FakeSecretKeyring();
        keyring.SetSecret(legacyService, "legacy-key", "legacy-value");

        var permissions = new FakePermissionProvider(supportsPosix: true);
        using var stderr = new StringWriter();

        // 1. Custom ConfigDirectory does NOT see legacy service entries.
        var customStore = new CrossPlatformSecretStore(
            customPaths,
            stderr,
            keyring,
            permissions,
            simulateWindows: false,
            getEnvironmentVariable: static _ => null,
            defaultConfigDirectoryOverride: defaultPaths.ConfigDirectory);
        Assert.Null(customStore.TryGetSecret("dotrack.mirror", "legacy-key"));
        Assert.Empty(customStore.ListKeys("dotrack.mirror"));
        Assert.False(customStore.DeleteSecret("dotrack.mirror", "legacy-key"));

        // 2. Setting DOTRACK_HOME disables legacy fallback even when pointing at the same ConfigDirectory.
        var envOverrideStore = new CrossPlatformSecretStore(
            defaultPaths,
            stderr,
            keyring,
            permissions,
            simulateWindows: false,
            getEnvironmentVariable: static key => key == "DOTRACK_HOME" ? "/tmp/explicit-home" : null,
            defaultConfigDirectoryOverride: defaultPaths.ConfigDirectory);
        Assert.Null(envOverrideStore.TryGetSecret("dotrack.mirror", "legacy-key"));
        Assert.Empty(envOverrideStore.ListKeys("dotrack.mirror"));
        Assert.False(envOverrideStore.DeleteSecret("dotrack.mirror", "legacy-key"));

        // 3. Default ConfigDirectory without DOTRACK_HOME seamlessly reads, lists, writes (namespaced), and deletes legacy entries.
        var defaultStore = new CrossPlatformSecretStore(
            defaultPaths,
            stderr,
            keyring,
            permissions,
            simulateWindows: false,
            getEnvironmentVariable: static _ => null,
            defaultConfigDirectoryOverride: defaultPaths.ConfigDirectory);
        Assert.Equal("legacy-value", defaultStore.TryGetSecret("dotrack.mirror", "legacy-key"));
        Assert.Equal(["legacy-key"], defaultStore.ListKeys("dotrack.mirror"));

        defaultStore.SetSecret("dotrack.mirror", "new-key", "new-value");
        Assert.Null(keyring.TryGetSecret(legacyService, "new-key"));
        Assert.Equal("new-value", keyring.TryGetSecret(defaultStore.GetKeyringServiceName("dotrack.mirror"), "new-key"));
        Assert.Equal(["legacy-key", "new-key"], defaultStore.ListKeys("dotrack.mirror"));

        Assert.True(defaultStore.DeleteSecret("dotrack.mirror", "legacy-key"));
        Assert.Null(defaultStore.TryGetSecret("dotrack.mirror", "legacy-key"));
        Assert.Null(keyring.TryGetSecret(legacyService, "legacy-key"));
    }

    [Fact]
    public void WindowsDpapi_RoundTripsEncryptedPayloadAndRejectsCorruptCiphertext()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var stderr = new StringWriter();
        var store = new CrossPlatformSecretStore(_paths, stderr, simulateWindows: true);

        const string secretValue = "dpapi-protected-relay-secret-value";
        store.SetSecret("dotrack.mirror", "relay-secret", secretValue);

        var filePath = CrossPlatformSecretStore.GetScopeFilePath(_paths, "dotrack.mirror");
        Assert.True(File.Exists(filePath));
        var rawFileText = File.ReadAllText(filePath);
        Assert.DoesNotContain(secretValue, rawFileText, StringComparison.Ordinal);
        Assert.Contains("\"dpapi\"", rawFileText, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(secretValue, store.TryGetSecret("dotrack.mirror", "relay-secret"));
        Assert.Equal(["relay-secret"], store.ListKeys("dotrack.mirror"));

        // Corrupt ciphertext -> SecretStoreException without leaking raw value.
        File.WriteAllText(
            filePath,
            """{"schemaVersion":1,"entries":{"relay-secret":{"protection":"dpapi","secretPayload":"not-valid-base64!!!"}}}""");
        var ex = Assert.Throws<SecretStoreException>(() => store.TryGetSecret("dotrack.mirror", "relay-secret"));
        Assert.Contains("DPAPI", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostBuilder_UseSecretStore_WiresCommandContextAndDi()
    {
        var memoryStore = new InMemorySecretStore();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await new DotrackHostBuilder()
            .UseHomeDirectory(_tempDir)
            .UseEnvironmentVariables(new Dictionary<string, string?>())
            .UseStandardOutput(stdout)
            .UseStandardError(stderr)
            .UseSecretStore(memoryStore)
            .AddCommand<SecretProbeCommand>()
            .RunAsync(["secret-probe"]);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal("stored-ok", stdout.ToString().Trim());
        Assert.Equal("tok_abc", memoryStore.TryGetSecret("dotrack.mirror", "token"));
    }

    [Fact]
    public void MacOsKeychain_SetViaStdinNeverInArgv_RoundTripsUnicodeAndNewlines_AndListsAndDeletes()
    {
        var runner = new FakeKeychainProcessRunner();
        var keyring = new MacOsKeychainSecretKeyring(runner, simulateMacOs: true);

        Assert.True(keyring.IsAvailable);

        const string complexSecret = "seed_\"quotes\"_中文\nline2";
        keyring.SetSecret("Dotrack.Secrets.dotrack.mirror", "device-private-key", complexSecret);

        // Secret must NEVER appear in process argv — only interactive `-i` with encoded stdin payload.
        var setCall = runner.Invocations.Last();
        Assert.Equal(["-i"], setCall.Arguments);
        Assert.NotNull(setCall.StandardInput);
        Assert.DoesNotContain(complexSecret, string.Join(' ', setCall.Arguments), StringComparison.Ordinal);
        Assert.Contains("add-generic-password -U -s \"Dotrack.Secrets.dotrack.mirror\" -a \"device-private-key\" -w dtk1:", setCall.StandardInput, StringComparison.Ordinal);

        Assert.Equal(complexSecret, keyring.TryGetSecret("Dotrack.Secrets.dotrack.mirror", "device-private-key"));
        Assert.Null(keyring.TryGetSecret("Dotrack.Secrets.dotrack.mirror", "missing-key"));

        // Verify `dump-keychain` parser filters strictly by `class: "genp"` and matching service name.
        runner.DumpKeychainOutput = """
            keychain: "/Users/test/Library/Keychains/login.keychain-db"
            class: "genp"
            attributes:
                "acct"<blob>="device-private-key"
                "svce"<blob>="Dotrack.Secrets.dotrack.mirror"
            class: "genp"
            attributes:
                "acct"<blob>="device-grant-token:win-node"
                "svce"<blob>="Dotrack.Secrets.dotrack.mirror"
            class: "genp"
            attributes:
                "acct"<blob>="other-key"
                "svce"<blob>="Dotrack.Secrets.other.plugin"
            class: "inet"
            attributes:
                "acct"<blob>="ignored-inet"
                "svce"<blob>="Dotrack.Secrets.dotrack.mirror"
            """;

        Assert.Equal(["device-grant-token:win-node", "device-private-key"], keyring.ListAccounts("Dotrack.Secrets.dotrack.mirror"));
        Assert.True(keyring.DeleteSecret("Dotrack.Secrets.dotrack.mirror", "device-private-key"));
        Assert.False(keyring.DeleteSecret("Dotrack.Secrets.dotrack.mirror", "device-private-key"));
        Assert.Null(keyring.TryGetSecret("Dotrack.Secrets.dotrack.mirror", "device-private-key"));
    }

    [Fact]
    public void MacOsKeychain_InteractiveStderrFailure_ThrowsSecretStoreException_AndFallsBackWhenAllowed()
    {
        var runner = new FakeKeychainProcessRunner
        {
            SimulateLockedKeychainOnWrite = true,
        };
        var keyring = new MacOsKeychainSecretKeyring(runner, simulateMacOs: true);
        Assert.True(keyring.IsAvailable);

        // Even when `security -i` exits 0 with stderr error, SetSecret must fail closed when fallback is disabled.
        using var stderr1 = new StringWriter();
        var strictStore = new CrossPlatformSecretStore(
            _paths,
            stderr1,
            keyring: keyring,
            permissions: new FakePermissionProvider(supportsPosix: true),
            simulateWindows: false);

        var ex = Assert.Throws<SecretStoreException>(() => strictStore.SetSecret("dotrack.mirror", "device-private-key", "secret-abc"));
        Assert.Contains("User interaction is not allowed", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-abc", ex.Message, StringComparison.Ordinal);

        // When AllowClearTextFallback is enabled (e.g., headless SSH macOS with locked login keychain), falls back to 0600 file cleanly.
        using var stderr2 = new StringWriter();
        var permissions = new FakePermissionProvider(supportsPosix: true);
        var fallbackStore = new CrossPlatformSecretStore(
            _paths,
            stderr2,
            keyring: keyring,
            permissions: permissions,
            simulateWindows: false);

        fallbackStore.SetSecret(
            "dotrack.mirror",
            "device-private-key",
            "secret-abc",
            new SecretStoreOptions { AllowClearTextFallback = true });

        Assert.Contains("falling back to owner-only (0600)", stderr2.ToString(), StringComparison.Ordinal);
        Assert.Equal("secret-abc", fallbackStore.TryGetSecret("dotrack.mirror", "device-private-key"));
        Assert.Contains(CrossPlatformSecretStore.GetScopeFilePath(_paths, "dotrack.mirror"), permissions.RestrictedPaths);
    }

    [Fact]
    public void MacOsKeychain_UnavailableWhenNonMacOrDefaultKeychainMissing()
    {
        var runner = new FakeKeychainProcessRunner { DefaultKeychainAvailable = false };
        Assert.False(new MacOsKeychainSecretKeyring(runner, simulateMacOs: true).IsAvailable);
        Assert.False(new MacOsKeychainSecretKeyring(new FakeKeychainProcessRunner(), simulateMacOs: false).IsAvailable);
    }

    [Command("secret-probe", Description = "Verifies ISecretStore wiring via DI and context.")]
    private sealed class SecretProbeCommand(ISecretStore injectedStore) : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            Assert.Same(injectedStore, context.Secrets);
            Assert.Same(injectedStore, context.Services.GetRequiredService<ISecretStore>());

            context.Secrets.SetSecret("dotrack.mirror", "token", "tok_abc");
            Assert.Equal("tok_abc", context.Secrets.TryGetSecret("dotrack.mirror", "token"));
            context.Output.WriteResultLine("stored-ok");
            return Task.FromResult(ExitCodes.Success);
        }
    }

    private sealed class TestHostPaths(string root) : IHostPaths
    {
        public string HomeDirectory => root;

        public string ConfigDirectory => Path.Combine(root, "config");

        public string DataDirectory => Path.Combine(root, "data");

        public string CacheDirectory => Path.Combine(root, "cache");

        public string PluginsDirectory => Path.Combine(root, "data", "plugins");
    }

    private sealed class FakePermissionProvider(bool supportsPosix) : ISecretFilePermissionProvider
    {
        public List<string> RestrictedPaths { get; } = [];

        public string? OverlyPermissiveMode { get; set; }

        public bool SupportsPosixModes => supportsPosix;

        public void SetOwnerReadWriteOnly(string filePath) => RestrictedPaths.Add(filePath);

        public bool HasOverlyPermissiveMode(string filePath, out string? modeDescription)
        {
            modeDescription = OverlyPermissiveMode;
            return !string.IsNullOrEmpty(OverlyPermissiveMode);
        }
    }

    private sealed class FakeSecretKeyring : ISecretKeyring
    {
        private readonly Dictionary<(string Service, string Account), string> _items = [];

        public bool IsAvailable => true;

        public void SetSecret(string serviceName, string accountName, string secretValue)
            => _items[(serviceName, accountName)] = secretValue;

        public string? TryGetSecret(string serviceName, string accountName)
            => _items.TryGetValue((serviceName, accountName), out var value) ? value : null;

        public bool DeleteSecret(string serviceName, string accountName)
            => _items.Remove((serviceName, accountName));

        public IReadOnlyList<string> ListAccounts(string serviceName)
            => _items.Keys
                .Where(k => string.Equals(k.Service, serviceName, StringComparison.OrdinalIgnoreCase))
                .Select(static k => k.Account)
                .ToArray();
    }

    private sealed class FakeKeychainProcessRunner : IKeychainProcessRunner
    {
        private readonly Dictionary<(string Service, string Account), string> _store = [];

        public bool DefaultKeychainAvailable { get; set; } = true;

        public bool SimulateLockedKeychainOnWrite { get; set; }

        public string DumpKeychainOutput { get; set; } = string.Empty;

        public List<(IReadOnlyList<string> Arguments, string? StandardInput)> Invocations { get; } = [];

        public bool ExecutableExists(string executablePath) =>
            string.Equals(executablePath, MacOsKeychainSecretKeyring.SecurityExecutablePath, StringComparison.Ordinal);

        public KeychainProcessResult Run(
            string executablePath,
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            TimeSpan? timeout = null)
        {
            Invocations.Add((arguments.ToArray(), standardInput));

            if (arguments.Count >= 1 && arguments[0] == "default-keychain")
            {
                return DefaultKeychainAvailable
                    ? new KeychainProcessResult(0, "    \"/Users/test/Library/Keychains/login.keychain-db\"\n", string.Empty)
                    : new KeychainProcessResult(51, string.Empty, "security: SecKeychainCopyDefault: A default keychain could not be found.\n");
            }

            if (arguments.Count == 1 && arguments[0] == "-i")
            {
                if (SimulateLockedKeychainOnWrite)
                {
                    // Reproduces real macOS `security -i` behavior: exit 0 on EOF with error on stderr.
                    return new KeychainProcessResult(0, string.Empty, "security: SecKeychainItemCreateFromContent (<default>): User interaction is not allowed.\n");
                }

                var input = (standardInput ?? string.Empty).Trim();
                var m = System.Text.RegularExpressions.Regex.Match(
                    input,
                    @"^add-generic-password -U -s ""([^""]+)"" -a ""([^""]+)"" -w (\S+)$");
                if (!m.Success)
                {
                    return new KeychainProcessResult(1, string.Empty, "invalid interactive command");
                }

                _store[(m.Groups[1].Value, m.Groups[2].Value)] = m.Groups[3].Value;
                return new KeychainProcessResult(0, string.Empty, string.Empty);
            }

            if (arguments.Count >= 6 && arguments[0] == "find-generic-password")
            {
                var svc = arguments[2];
                var acct = arguments[4];
                return _store.TryGetValue((svc, acct), out var val)
                    ? new KeychainProcessResult(0, val + "\n", string.Empty)
                    : new KeychainProcessResult(44, string.Empty, "The specified item could not be found in the keychain.\n");
            }

            if (arguments.Count >= 5 && arguments[0] == "delete-generic-password")
            {
                var svc = arguments[2];
                var acct = arguments[4];
                return _store.Remove((svc, acct))
                    ? new KeychainProcessResult(0, string.Empty, string.Empty)
                    : new KeychainProcessResult(44, string.Empty, "not found\n");
            }

            if (arguments.Count == 1 && arguments[0] == "dump-keychain")
            {
                return new KeychainProcessResult(0, DumpKeychainOutput, string.Empty);
            }

            return new KeychainProcessResult(1, string.Empty, "unsupported");
        }
    }
}
