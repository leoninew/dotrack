using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Host.Tests.Plugins;
using Xunit;

namespace Dotrack.Host.Tests.Doctor;

/// <summary>
/// Dual-target (<c>net8.0</c> and <c>net10.0</c>) real subprocess E2E tests for <c>dotrack doctor</c>
/// covering healthy environments, corrupt <c>config.json</c>, tampered plugin SHA-256, drifted <c>command-index.json</c>,
/// unreachable/unauthenticated loopback HTTP sources, <c>--skip-network</c>, and <c>degraded</c> plugins.
/// </summary>
public sealed class DoctorE2ETests(HostPluginPackageFixture fixture)
    : IClassFixture<HostPluginPackageFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"dotrack-t10-e2e-{Guid.NewGuid():N}");
    private readonly string _hostAssemblyPath = Path.Combine(AppContext.BaseDirectory, "Dotrack.Host.dll");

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
    public async Task Doctor_HealthyEnvironment_TamperedPlugin_AndDriftedIndex_E2E()
    {
        var homeDir = CreateIsolatedHome("healthy-tamper-drift");

        // 1. Fresh healthy environment (--skip-network & --no-plugin) -> exit code 0, clean JSON stdout
        var fresh = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json", "--verbose"]);
        Assert.Equal(ExitCodes.Success, fresh.ExitCode);
        using (var doc = JsonDocument.Parse(fresh.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("healthy").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("fail").GetInt32());
        }

        var noPluginDoctor = await RunHostAsync(homeDir, ["--no-plugin", "doctor", "--skip-network"]);
        Assert.Equal(ExitCodes.Success, noPluginDoctor.ExitCode);
        Assert.Contains("Summary:", noPluginDoctor.Stdout, StringComparison.Ordinal);

        // Invalid --timeout -> exit code 2
        var badTimeout = await RunHostAsync(homeDir, ["doctor", "--timeout", "0"]);
        Assert.Equal(ExitCodes.UsageError, badTimeout.ExitCode);

        // 2. Install BasicTestPlugin -> doctor still returns 0
        var install = await RunHostAsync(homeDir, ["plugin", "install", fixture.BasicNupkgPath]);
        Assert.Equal(ExitCodes.Success, install.ExitCode);

        var afterInstall = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"]);
        Assert.Equal(ExitCodes.Success, afterInstall.ExitCode);
        using (var doc = JsonDocument.Parse(afterInstall.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("healthy").GetBoolean());
            var pluginCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
                .Single(e => e.GetProperty("name").GetString() == "plugin.Dotrack.TestPlugins.Basic");
            Assert.Equal("pass", pluginCheck.GetProperty("status").GetString());
        }

        // 3. Drift command-index.json with an orphan entry -> doctor detects drift & returns 1
        var indexPath = Path.Combine(homeDir, "data", "command-index.json");
        var originalIndex = await File.ReadAllTextAsync(indexPath);
        await File.WriteAllTextAsync(
            indexPath,
            """
            {
              "schemaVersion": 1,
              "commands": [
                { "name": "hello", "pluginId": "Dotrack.TestPlugins.Basic", "aliases": ["hi"] },
                { "name": "orphan-cmd", "pluginId": "Dotrack.DoesNotExist", "aliases": [] }
              ]
            }
            """);

        var drifted = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"]);
        Assert.Equal(ExitCodes.RuntimeError, drifted.ExitCode);
        using (var doc = JsonDocument.Parse(drifted.Stdout))
        {
            Assert.False(doc.RootElement.GetProperty("healthy").GetBoolean());
            var indexCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
                .Single(e => e.GetProperty("name").GetString() == "command-index.consistency");
            Assert.Equal("fail", indexCheck.GetProperty("status").GetString());
            Assert.Contains("orphan-cmd", indexCheck.GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        // Restore index, then tamper installed DLL byte -> doctor detects SHA-256 failure & returns 1
        await File.WriteAllTextAsync(indexPath, originalIndex);
        var dllPath = Directory.GetFiles(Path.Combine(homeDir, "data", "plugins"), "BasicTestPlugin.dll", SearchOption.AllDirectories).First();
        var bytes = await File.ReadAllBytesAsync(dllPath);
        bytes[^1] ^= 0x55;
        await File.WriteAllBytesAsync(dllPath, bytes);

        var tampered = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"]);
        Assert.Equal(ExitCodes.RuntimeError, tampered.ExitCode);
        using (var doc = JsonDocument.Parse(tampered.Stdout))
        {
            var pluginCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
                .Single(e => e.GetProperty("name").GetString() == "plugin.Dotrack.TestPlugins.Basic");
            Assert.Equal("fail", pluginCheck.GetProperty("status").GetString());
            Assert.Contains("SHA-256", pluginCheck.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Doctor_CorruptConfigJson_StillEmitsStructuredJsonAndReturns1_E2E()
    {
        var homeDir = CreateIsolatedHome("corrupt-config");
        var configDir = Path.Combine(homeDir, "config");
        Directory.CreateDirectory(configDir);
        await File.WriteAllTextAsync(Path.Combine(configDir, "config.json"), "{ broken-json");

        var doctor = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"]);
        Assert.Equal(ExitCodes.RuntimeError, doctor.ExitCode);

        using var doc = JsonDocument.Parse(doctor.Stdout);
        Assert.False(doc.RootElement.GetProperty("healthy").GetBoolean());
        var configCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
            .Single(e => e.GetProperty("name").GetString() == "config.base");
        Assert.Equal("fail", configCheck.GetProperty("status").GetString());
        Assert.Contains("malformed JSON", configCheck.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Doctor_UnauthenticatedAndUnreachableLoopbackSources_AndSkipNetwork_E2E()
    {
        var homeDir = CreateIsolatedHome("network-sources");
        await RunHostAsync(homeDir, ["source", "disable", "nuget.org"]);

        // 1. Start minimal loopback TCP server returning HTTP 401 Unauthorized
        using var unauthListener = new TcpListener(IPAddress.Loopback, 0);
        unauthListener.Start();
        var unauthPort = ((IPEndPoint)unauthListener.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                try
                {
                    using var client = await unauthListener.AcceptTcpClientAsync(cts.Token);
                    await using var stream = client.GetStream();
                    var buffer = new byte[1024];
                    _ = await stream.ReadAsync(buffer, cts.Token);
                    var response = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 401 Unauthorized\r\n" +
                        "Content-Length: 12\r\n" +
                        "Connection: close\r\n\r\n" +
                        "Unauthorized");
                    await stream.WriteAsync(response, cts.Token);
                    await stream.FlushAsync(cts.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException or ObjectDisposedException)
                {
                    break;
                }
            }
        });

        // 2. Find a guaranteed closed loopback port for unreachable probe
        int closedPort;
        using (var probeListener = new TcpListener(IPAddress.Loopback, 0))
        {
            probeListener.Start();
            closedPort = ((IPEndPoint)probeListener.LocalEndpoint).Port;
            probeListener.Stop();
        }

        try
        {
            await RunHostAsync(homeDir, ["source", "add", "auth-feed", $"http://127.0.0.1:{unauthPort}/v3/index.json"]);
            await RunHostAsync(homeDir, ["source", "add", "dead-feed", $"http://127.0.0.1:{closedPort}/v3/index.json"]);

            // Live doctor detects both 401 auth failure and unreachable endpoint -> exit code 1
            var live = await RunHostAsync(homeDir, ["doctor", "--timeout", "10", "--output", "json"]);
            Assert.Equal(ExitCodes.RuntimeError, live.ExitCode);
            using (var doc = JsonDocument.Parse(live.Stdout))
            {
                var checks = doc.RootElement.GetProperty("checks").EnumerateArray().ToArray();
                var authCheck = checks.Single(e => e.GetProperty("name").GetString() == "source.auth-feed");
                Assert.Equal("fail", authCheck.GetProperty("status").GetString());
                Assert.Contains("401", authCheck.GetProperty("message").GetString(), StringComparison.Ordinal);

                var deadCheck = checks.Single(e => e.GetProperty("name").GetString() == "source.dead-feed");
                Assert.Equal("fail", deadCheck.GetProperty("status").GetString());
            }

            // --skip-network skips both HTTP probes -> exit code 0
            var skipped = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"]);
            Assert.Equal(ExitCodes.Success, skipped.ExitCode);
            using (var doc = JsonDocument.Parse(skipped.Stdout))
            {
                Assert.True(doc.RootElement.GetProperty("healthy").GetBoolean());
            }
        }
        finally
        {
            await cts.CancelAsync();
            unauthListener.Stop();
            await serverTask;
        }
    }

    [Fact]
    public async Task Doctor_DetectsDegradedPluginAndEmitsRemediation_E2E()
    {
        var homeDir = CreateIsolatedHome("degraded-plugin");

        // Install BrokenInitPlugin and invoke its command once to trigger degradation isolation
        var install = await RunHostAsync(homeDir, ["plugin", "install", fixture.BrokenInitNupkgPath]);
        Assert.Equal(ExitCodes.Success, install.ExitCode);

        var brokenRun = await RunHostAsync(homeDir, ["broken"]);
        Assert.Equal(ExitCodes.RuntimeError, brokenRun.ExitCode);

        var doctor = await RunHostAsync(homeDir, ["doctor", "--skip-network", "--output", "json"]);
        Assert.Equal(ExitCodes.RuntimeError, doctor.ExitCode);

        using var doc = JsonDocument.Parse(doctor.Stdout);
        Assert.False(doc.RootElement.GetProperty("healthy").GetBoolean());
        var checks = doc.RootElement.GetProperty("checks").EnumerateArray().ToArray();

        var pluginCheck = checks.Single(e => e.GetProperty("name").GetString() == "plugin.Dotrack.TestPlugins.BrokenInit");
        Assert.Equal("fail", pluginCheck.GetProperty("status").GetString());
        Assert.Contains("degraded", pluginCheck.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("plugin uninstall", pluginCheck.GetProperty("remediation").GetString(), StringComparison.OrdinalIgnoreCase);

        var degradedSummary = checks.Single(e => e.GetProperty("name").GetString() == "plugins.degraded-summary");
        Assert.Equal("fail", degradedSummary.GetProperty("status").GetString());
    }

    private string CreateIsolatedHome(string name)
    {
        var dir = Path.Combine(_tempRoot, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunHostAsync(
        string homeDir,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? extraEnv = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        psi.ArgumentList.Add(_hostAssemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["DOTRACK_HOME"] = homeDir;
        psi.Environment.Remove("DOTRACK_NO_PLUGIN");
        psi.Environment.Remove("DOTRACK_PROFILE");
        psi.Environment.Remove("DOTRACK_OUTPUT");
        psi.Environment.Remove("DOTRACK_OUTPUT_FORMAT");
        psi.Environment.Remove("DOTRACK_VERBOSE");
        psi.Environment.Remove("DOTRACK_NUGET_CONFIG");

        if (extraEnv is not null)
        {
            foreach (var (k, v) in extraEnv)
            {
                if (v is null)
                {
                    psi.Environment.Remove(k);
                }
                else
                {
                    psi.Environment[k] = v;
                }
            }
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch Dotrack.Host subprocess.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        return (process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}
