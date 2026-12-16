using System.Text;
using System.Text.Json;
using DotRack.Abstractions.Commands;
using DotRack.Core.Configuration;
using DotRack.Plugins.Registry;
using Xunit;

namespace DotRack.Plugins.Tests.NuGet;

public sealed class LoopbackPrivateNuGetV3Tests(NuGetPluginFeedFixture fixture)
    : IClassFixture<NuGetPluginFeedFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t09-http-{Guid.NewGuid():N}");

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
    public async Task PrivateV3Feed_BasicAuth_InstallAndNoCacheUpgrade_SucceedsOverRealHttp()
    {
        const string expectedUser = "ci-bot";
        const string expectedPat = "ghp_REAL_LOOPBACK_BASIC_PAT_987654";

        await using var server = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBasic(expectedUser, expectedPat, wrongSecretStatusCode: 403));
        server.PublishPackage("DotRack.TestPlugins.Basic", "1.0.0", fixture.BasicV100Nupkg);

        var homeDir = Path.Combine(_tempRoot, "basic-home");
        Directory.CreateDirectory(homeDir);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["CORP_BASIC_PAT"] = expectedPat,
        };

        await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"], env);
        var addRes = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["source", "add", "corp-basic", server.ServiceIndexUrl, "--auth", "basic", "--username", expectedUser, "--secret-ref", "env:CORP_BASIC_PAT"],
            env);
        Assert.Equal(ExitCodes.Success, addRes.ExitCode);

        // 1. Install 1.0.0 via real NuGet.Protocol HTTP V3 + Basic auth
        var installRes = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "corp-basic", "--no-cache", "--output", "json"],
            env);
        Assert.Equal(ExitCodes.Success, installRes.ExitCode);
        Assert.True(server.RequestCount >= 2);
        using (var doc = JsonDocument.Parse(installRes.Stdout))
        {
            Assert.Equal("1.0.0", doc.RootElement.GetProperty("version").GetString());
            Assert.Equal("corp-basic", doc.RootElement.GetProperty("source").GetString());
        }

        // 2. Publish 1.1.0 dynamically and upgrade with --no-cache
        server.PublishPackage("DotRack.TestPlugins.Basic", "1.1.0", fixture.BasicV110Nupkg);

        var upgradeRes = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "upgrade", "DotRack.TestPlugins.Basic", "--source", "corp-basic", "--no-cache", "--output", "json"],
            env);
        Assert.Equal(ExitCodes.Success, upgradeRes.ExitCode);
        using (var doc = JsonDocument.Parse(upgradeRes.Stdout))
        {
            var item = doc.RootElement.GetProperty("results")[0];
            Assert.Equal("upgraded", item.GetProperty("status").GetString());
            Assert.Equal("1.0.0", item.GetProperty("previousVersion").GetString());
            Assert.Equal("1.1.0", item.GetProperty("newVersion").GetString());
        }
    }

    [Fact]
    public async Task PrivateV3Feed_ApiKeyAndBearerToken_InstallOverRealHttp()
    {
        const string expectedApiKey = "corp-apikey-secret-42";
        const string expectedBearer = "eyJhbGciOiJSUzI1NiJ9.real-loopback-bearer";

        // 1. API Key with custom header X-Corp-NuGet-Key
        await using (var apiKeyServer = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireApiKey(expectedApiKey, "X-Corp-NuGet-Key")))
        {
            apiKeyServer.PublishPackage("DotRack.TestPlugins.Basic", "1.0.0", fixture.BasicV100Nupkg);

            var homeDir = Path.Combine(_tempRoot, "apikey-home");
            Directory.CreateDirectory(homeDir);
            var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DOTRACK_SOURCE_CORP_APIKEY_API_KEY"] = expectedApiKey,
            };

            await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"], env);
            await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["source", "add", "corp-apikey", apiKeyServer.ServiceIndexUrl, "--auth", "apikey", "--api-key-header", "X-Corp-NuGet-Key"],
                env);

            var res = await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "corp-apikey", "--no-cache", "--output", "json"],
                env);
            Assert.Equal(ExitCodes.Success, res.ExitCode);
            using var doc = JsonDocument.Parse(res.Stdout);
            Assert.Equal("1.0.0", doc.RootElement.GetProperty("version").GetString());
        }

        // 2. Bearer Token via --password-stdin one-shot input
        await using (var bearerServer = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBearer(expectedBearer)))
        {
            bearerServer.PublishPackage("DotRack.TestPlugins.Basic", "1.1.0", fixture.BasicV110Nupkg);

            var homeDir = Path.Combine(_tempRoot, "bearer-home");
            Directory.CreateDirectory(homeDir);

            await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"]);
            await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["source", "add", "corp-bearer", bearerServer.ServiceIndexUrl, "--auth", "bearer"]);

            var res = await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "corp-bearer", "--password-stdin", "--no-cache", "--output", "json"],
                stdinText: expectedBearer + "\n");
            Assert.Equal(ExitCodes.Success, res.ExitCode);
            Assert.DoesNotContain(expectedBearer, res.Stdout, StringComparison.Ordinal);
            Assert.DoesNotContain(expectedBearer, res.Stderr, StringComparison.Ordinal);
            using var doc = JsonDocument.Parse(res.Stdout);
            Assert.Equal("1.1.0", doc.RootElement.GetProperty("version").GetString());
        }
    }

    [Fact]
    public async Task PrivateV3Feed_AuthFailures401And403_ReturnClearDiagnosticsWithZeroSecretLeakage()
    {
        const string expectedUser = "ci-bot";
        const string expectedPat = "REAL_GOOD_PAT_12345";
        const string wrongPat = "SUPER_SECRET_WRONG_PAT_DO_NOT_LEAK_999";
        const string wrongBearer = "SUPER_SECRET_WRONG_BEARER_DO_NOT_LEAK_888";
        var wrongBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{expectedUser}:{wrongPat}"));

        // 1. HTTP 401 Unauthorized (missing and wrong Basic/PAT credentials)
        await using (var basicServer = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBasic(expectedUser, expectedPat, wrongSecretStatusCode: 401)))
        {
            basicServer.PublishPackage("DotRack.TestPlugins.Basic", "1.0.0", fixture.BasicV100Nupkg);

            var homeDir = Path.Combine(_tempRoot, "authfail-401-home");
            Directory.CreateDirectory(homeDir);

            await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"]);
            await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["source", "add", "private-corp", basicServer.ServiceIndexUrl, "--auth", "basic", "--username", expectedUser]);

            var unauth = await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "private-corp", "--no-cache"]);
            Assert.Equal(ExitCodes.RuntimeError, unauth.ExitCode);
            Assert.Contains("401", unauth.Stderr, StringComparison.Ordinal);
            Assert.Contains("Unauthorized", unauth.Stderr, StringComparison.Ordinal);
            Assert.Contains("private-corp", unauth.Stderr, StringComparison.Ordinal);
            Assert.Contains(basicServer.ServiceIndexUrl, unauth.Stderr, StringComparison.Ordinal);
            Assert.Contains("DOTRACK_SOURCE_PRIVATE_CORP_PASSWORD", unauth.Stderr, StringComparison.Ordinal);

            var wrongBasic = await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "private-corp", "--password-env", "WRONG_PAT_ENV", "--no-cache"],
                new Dictionary<string, string?> { ["WRONG_PAT_ENV"] = wrongPat });
            Assert.Equal(ExitCodes.RuntimeError, wrongBasic.ExitCode);
            Assert.Contains("401", wrongBasic.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain(wrongPat, wrongBasic.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain(wrongBase64, wrongBasic.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain(wrongPat, wrongBasic.Stdout, StringComparison.Ordinal);
        }

        // 2. HTTP 403 Forbidden (unauthorized Bearer token) with zero secret leakage
        await using (var bearerServer = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBearer("REAL_VALID_BEARER_TOKEN", wrongSecretStatusCode: 403)))
        {
            bearerServer.PublishPackage("DotRack.TestPlugins.Basic", "1.0.0", fixture.BasicV100Nupkg);

            var homeDir = Path.Combine(_tempRoot, "authfail-403-home");
            Directory.CreateDirectory(homeDir);

            await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"]);
            await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["source", "add", "private-bearer", bearerServer.ServiceIndexUrl, "--auth", "bearer"]);

            var forbidden = await NuGetHostTestHarness.RunAsync(
                homeDir,
                ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "private-bearer", "--password-env", "WRONG_BEARER_ENV", "--no-cache"],
                new Dictionary<string, string?> { ["WRONG_BEARER_ENV"] = wrongBearer });
            Assert.Equal(ExitCodes.RuntimeError, forbidden.ExitCode);
            Assert.Contains("403", forbidden.Stderr, StringComparison.Ordinal);
            Assert.Contains("Forbidden", forbidden.Stderr, StringComparison.Ordinal);
            Assert.Contains("private-bearer", forbidden.Stderr, StringComparison.Ordinal);
            Assert.Contains(bearerServer.ServiceIndexUrl, forbidden.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain(wrongBearer, forbidden.Stderr, StringComparison.Ordinal);
            Assert.DoesNotContain(wrongBearer, forbidden.Stdout, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task PrivateV3Feed_TamperedUpgradePackage_FailsSha256AndRollsBackKeepingOldVersionIntact()
    {
        await using var server = new LoopbackNuGetV3Server();
        server.PublishPackage("DotRack.TestPlugins.Basic", "1.0.0", fixture.BasicV100Nupkg);

        var homeDir = Path.Combine(_tempRoot, "rollback-home");
        Directory.CreateDirectory(homeDir);

        await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"]);
        await NuGetHostTestHarness.RunAsync(homeDir, ["source", "add", "v3-rollback", server.ServiceIndexUrl]);

        // 1. Install clean 1.0.0
        var install100 = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.Basic", "--source", "v3-rollback", "--no-cache"]);
        Assert.Equal(ExitCodes.Success, install100.ExitCode);

        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: homeDir);
        var v100Dir = Path.Combine(paths.PluginsDirectory, "DotRack.TestPlugins.Basic", "1.0.0");
        Assert.True(Directory.Exists(v100Dir));

        // 2. Publish tampered 2.0.0 and attempt upgrade with --no-cache
        server.PublishPackage("DotRack.TestPlugins.Basic", "2.0.0", fixture.BasicV200TamperedNupkg);

        var failedUpgrade = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "upgrade", "DotRack.TestPlugins.Basic", "--source", "v3-rollback", "--no-cache"]);
        Assert.Equal(ExitCodes.RuntimeError, failedUpgrade.ExitCode);
        Assert.Contains("SHA-256", failedUpgrade.Stderr, StringComparison.OrdinalIgnoreCase);

        // 3. Assert 1.0.0 remains Healthy in plugins.json & command-index.json, 2.0.0 dir not created, downloads cleaned
        var registryStore = new PluginRegistryStore();
        var registry = registryStore.LoadRegistry(paths);
        var entry = Assert.Single(registry.Plugins, p => p.Id == "DotRack.TestPlugins.Basic");
        Assert.Equal("1.0.0", entry.Version);
        Assert.Equal(PluginStatus.Healthy, entry.Status);
        Assert.True(entry.Enabled);
        Assert.True(Directory.Exists(v100Dir));
        Assert.False(Directory.Exists(Path.Combine(paths.PluginsDirectory, "DotRack.TestPlugins.Basic", "2.0.0")));

        var index = registryStore.LoadCommandIndex(paths);
        Assert.NotNull(index);
        Assert.Contains(index.Commands, r => r.PluginId == "DotRack.TestPlugins.Basic" && r.Name == "hello");

        var downloadsDir = Path.Combine(paths.CacheDirectory, "downloads");
        Assert.True(!Directory.Exists(downloadsDir) || Directory.GetFiles(downloadsDir).Length == 0);
    }

    [Fact]
    public async Task PrivateV3Feed_OptInNuGetConfigWithPercentEnvExpansion_InstallsSuccessfully()
    {
        const string expectedUser = "nugetcfg-user";
        const string expectedPass = "nugetcfg-secret-777";

        await using var server = new LoopbackNuGetV3Server(
            LoopbackNuGetV3Server.RequireBasic(expectedUser, expectedPass));
        server.PublishPackage("DotRack.TestPlugins.Basic", "1.0.0", fixture.BasicV100Nupkg);

        var homeDir = Path.Combine(_tempRoot, "nugetcfg-home");
        Directory.CreateDirectory(homeDir);
        var nugetConfigPath = Path.Combine(_tempRoot, "corp.nuget.config");
        File.WriteAllText(
            nugetConfigPath,
            $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="legacy-v3" value="{server.ServiceIndexUrl}" />
              </packageSources>
              <packageSourceCredentials>
                <legacy-v3>
                  <add key="Username" value="%LEGACY_USER%" />
                  <add key="ClearTextPassword" value="%LEGACY_PASS%" />
                </legacy-v3>
              </packageSourceCredentials>
            </configuration>
            """);

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["LEGACY_USER"] = expectedUser,
            ["LEGACY_PASS"] = expectedPass,
        };

        await NuGetHostTestHarness.RunAsync(homeDir, ["source", "disable", "nuget.org"], env);

        var installRes = await NuGetHostTestHarness.RunAsync(
            homeDir,
            ["plugin", "install", "DotRack.TestPlugins.Basic", "--nuget-config", nugetConfigPath, "--no-cache", "--output", "json"],
            env);
        Assert.Equal(ExitCodes.Success, installRes.ExitCode);
        using var doc = JsonDocument.Parse(installRes.Stdout);
        Assert.Equal("1.0.0", doc.RootElement.GetProperty("version").GetString());
        Assert.Equal("legacy-v3", doc.RootElement.GetProperty("source").GetString());
    }
}
