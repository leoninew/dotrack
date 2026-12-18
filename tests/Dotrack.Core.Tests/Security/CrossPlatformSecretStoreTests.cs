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
}
