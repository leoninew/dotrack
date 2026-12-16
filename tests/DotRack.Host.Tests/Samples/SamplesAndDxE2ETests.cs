using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DotRack.Abstractions.Commands;
using Xunit;

namespace DotRack.Host.Tests.Samples;

/// <summary>
/// Dual-target (<c>net8.0</c> and <c>net10.0</c>) automated E2E verification for:
/// 1) <c>samples/MinimalPlugin</c> and <c>samples/WhiteLabelHost</c> (copied to an isolated temp workspace so
///    <c>samples/</c> never accumulates <c>bin</c>/<c>obj</c> residue);
/// 2) Official <c>DotRack.Host</c> subprocess verification of <c>completion</c>, <c>config</c> masking + <c>--reveal</c>,
///    and <c>--no-plugin plugin init</c>.
/// </summary>
public sealed class SamplesAndDxE2ETests(SamplesWorkspaceFixture fixture)
    : IClassFixture<SamplesWorkspaceFixture>, IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"dotrack-t11-e2e-{Guid.NewGuid():N}");
    private readonly string _hostAssemblyPath = Path.Combine(AppContext.BaseDirectory, "DotRack.Host.dll");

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
    public async Task Samples_MinimalPluginPacksAndRunsInsideWhiteLabelHost_DualTargetE2E()
    {
        var acmeHome = Path.Combine(_tempRoot, "acme-home");
        Directory.CreateDirectory(acmeHome);

        var env = new Dictionary<string, string?>
        {
            ["ACME_HOME"] = acmeHome,
        };

        // 1. WhiteLabelHost version & completion script reflect 'AcmeCli' / 'acme'
        var versionRes = await RunAssemblyAsync(fixture.WhiteLabelHostDllPath, ["version", "--output", "json"], env);
        Assert.True(versionRes.ExitCode == ExitCodes.Success, versionRes.Stderr);
        using (var doc = JsonDocument.Parse(versionRes.Stdout))
        {
            Assert.Equal("AcmeCli", doc.RootElement.GetProperty("applicationName").GetString());
            Assert.Equal("acme", doc.RootElement.GetProperty("commandName").GetString());
        }

        var psScript = await RunAssemblyAsync(fixture.WhiteLabelHostDllPath, ["completion", "powershell"], env);
        Assert.Equal(ExitCodes.Success, psScript.ExitCode);
        Assert.Contains("Register-ArgumentCompleter -Native -CommandName 'acme'", psScript.Stdout, StringComparison.Ordinal);

        // 2. Install packed MinimalPlugin into WhiteLabelHost & execute `greet` command
        var installRes = await RunAssemblyAsync(
            fixture.WhiteLabelHostDllPath,
            ["plugin", "install", fixture.MinimalPluginNupkgPath, "--output", "json"],
            env);
        Assert.True(installRes.ExitCode == ExitCodes.Success, $"{installRes.Stderr}\n{installRes.Stdout}");
        using (var doc = JsonDocument.Parse(installRes.Stdout))
        {
            Assert.Equal("DotRack.Samples.MinimalPlugin", doc.RootElement.GetProperty("id").GetString());
        }

        // Dynamic completion suggests 'greet' and 'gr'
        var completeRes = await RunAssemblyAsync(fixture.WhiteLabelHostDllPath, ["__complete", "--line", "acme gr"], env);
        Assert.Equal(ExitCodes.Success, completeRes.ExitCode);
        Assert.Contains("greet", completeRes.Stdout, StringComparison.Ordinal);
        Assert.Contains("gr", completeRes.Stdout, StringComparison.Ordinal);

        // Execute MinimalPlugin command with config + typed options + json output
        var cfgSet = await RunAssemblyAsync(fixture.WhiteLabelHostDllPath, ["config", "set", "greet:prefix", "Howdy"], env);
        Assert.Equal(ExitCodes.Success, cfgSet.ExitCode);

        var greetRes = await RunAssemblyAsync(
            fixture.WhiteLabelHostDllPath,
            ["greet", "DotRack", "--times", "2", "--uppercase", "--output", "json"],
            env);
        Assert.True(greetRes.ExitCode == ExitCodes.Success, greetRes.Stderr);
        using (var doc = JsonDocument.Parse(greetRes.Stdout))
        {
            Assert.Equal("AcmeCli", doc.RootElement.GetProperty("host").GetString());
            Assert.Equal("Howdy", doc.RootElement.GetProperty("prefix").GetString());
            var msgs = doc.RootElement.GetProperty("messages").EnumerateArray().Select(e => e.GetString()!).ToArray();
            Assert.Equal(["HOWDY, DOTRACK!", "HOWDY, DOTRACK!"], msgs);
        }

        // Doctor passes in WhiteLabelHost
        var doctorRes = await RunAssemblyAsync(fixture.WhiteLabelHostDllPath, ["doctor", "--skip-network", "--output", "json"], env);
        Assert.Equal(ExitCodes.Success, doctorRes.ExitCode);
        using (var doc = JsonDocument.Parse(doctorRes.Stdout))
        {
            Assert.True(doc.RootElement.GetProperty("healthy").GetBoolean());
        }
    }

    [Fact]
    public async Task OfficialHost_CompletionMaskingAndPluginInit_SubprocessE2E()
    {
        var homeDir = Path.Combine(_tempRoot, "host-home");
        var scaffoldDir = Path.Combine(_tempRoot, "My.ScaffoldedPlugin");
        Directory.CreateDirectory(homeDir);
        var env = new Dictionary<string, string?> { ["DOTRACK_HOME"] = homeDir };

        // 1. completion bash/zsh/powershell work in official host
        foreach (var shell in new[] { "powershell", "bash", "zsh" })
        {
            var res = await RunAssemblyAsync(_hostAssemblyPath, ["completion", shell], env);
            Assert.Equal(ExitCodes.Success, res.ExitCode);
            Assert.Contains("__complete", res.Stdout, StringComparison.Ordinal);
        }

        // 2. Sensitive config masking + --reveal
        Assert.Equal(ExitCodes.Success, (await RunAssemblyAsync(_hostAssemblyPath, ["config", "set", "api:secret", "top-secret-42"], env)).ExitCode);
        var masked = await RunAssemblyAsync(_hostAssemblyPath, ["config", "get", "api:secret"], env);
        Assert.Equal(ExitCodes.Success, masked.ExitCode);
        Assert.Equal("********", masked.Stdout.Trim());

        var revealed = await RunAssemblyAsync(_hostAssemblyPath, ["config", "get", "api:secret", "--reveal"], env);
        Assert.Equal(ExitCodes.Success, revealed.ExitCode);
        Assert.Equal("top-secret-42", revealed.Stdout.Trim());

        // 3. --no-plugin plugin init works unconditionally
        var initRes = await RunAssemblyAsync(
            _hostAssemblyPath,
            ["--no-plugin", "plugin", "init", "My.ScaffoldedPlugin", "--dir", scaffoldDir, "--output", "json"],
            env);
        Assert.Equal(ExitCodes.Success, initRes.ExitCode);
        Assert.True(File.Exists(Path.Combine(scaffoldDir, "My.ScaffoldedPlugin.csproj")));
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAssemblyAsync(
        string assemblyPath,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?> extraEnv)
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

        psi.ArgumentList.Add(assemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment.Remove("DOTRACK_HOME");
        psi.Environment.Remove("DOTRACK_NO_PLUGIN");
        psi.Environment.Remove("ACME_HOME");
        psi.Environment.Remove("ACME_NO_PLUGIN");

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

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch dotnet subprocess.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        return (process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}

public sealed class SamplesWorkspaceFixture : IAsyncLifetime
{
    private readonly string _workspaceRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-samples-fixture-{Guid.NewGuid():N}");

    public string MinimalPluginNupkgPath { get; private set; } = string.Empty;

    public string WhiteLabelHostDllPath { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var repoRoot = FindRepoRoot();
        var feedDir = Path.Combine(_workspaceRoot, "feed");
        var packagesDir = Path.Combine(_workspaceRoot, "packages");
        var samplePluginDir = Path.Combine(_workspaceRoot, "MinimalPlugin");
        var sampleHostDir = Path.Combine(_workspaceRoot, "WhiteLabelHost");
        var packedPluginsDir = Path.Combine(_workspaceRoot, "packed-plugins");

        Directory.CreateDirectory(feedDir);
        Directory.CreateDirectory(packagesDir);
        Directory.CreateDirectory(samplePluginDir);
        Directory.CreateDirectory(sampleHostDir);
        Directory.CreateDirectory(packedPluginsDir);

        var testVersion = new DotRack.Core.Hosting.HostMetadata().Version;
        var configuration =
#if DEBUG
            "Debug";
#else
            "Release";
#endif

        // 1. Pack already-built platform packages (--no-build) into isolated local feed in ~2s without rebuilding src/.
        // Acquire the shared cross-process pack lock so parallel net8.0/net10.0 test fixtures never race on src/ obj/.
        var slnPath = Path.Combine(repoRoot, "DotRack.sln");
        (int ExitCode, string CombinedOutput) packRes;
        await using (await AcquirePackLockAsync().ConfigureAwait(false))
        {
            packRes = await RunDotnetAsync(
                ["pack", slnPath, "-c", configuration, "--no-build", "-o", feedDir, "-m:1", "-nr:false"],
                repoRoot).ConfigureAwait(false);
        }

        Assert.True(packRes.ExitCode == 0, $"Failed to pack DotRack.sln:\n{packRes.CombinedOutput}");

        var userNuGetCache = NuGet.Configuration.SettingsUtility.GetGlobalPackagesFolder(
            NuGet.Configuration.Settings.LoadDefaultSettings(repoRoot));

        var nugetConfig = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{System.Security.SecurityElement.Escape(packagesDir)}" />
              </config>
              <packageSources>
                <clear />
                <add key="dotrack-local" value="{System.Security.SecurityElement.Escape(feedDir)}" />
                <add key="user-cache" value="{System.Security.SecurityElement.Escape(userNuGetCache)}" />
              </packageSources>
            </configuration>
            """;
        var nugetConfigPath = Path.Combine(_workspaceRoot, "nuget.config");
        await File.WriteAllTextAsync(nugetConfigPath, nugetConfig, Encoding.UTF8).ConfigureAwait(false);

        // 2. Copy samples/MinimalPlugin and samples/WhiteLabelHost to temp so samples/ stays 100% clean
        CopyTopLevelFiles(Path.Combine(repoRoot, "samples", "MinimalPlugin"), samplePluginDir);
        CopyTopLevelFiles(Path.Combine(repoRoot, "samples", "WhiteLabelHost"), sampleHostDir);

        // 3. Pack MinimalPlugin (dual target net8.0;net10.0) using the local DotRack.Sdk package
        var minPluginCsproj = Path.Combine(samplePluginDir, "MinimalPlugin.csproj");
        var packMinRes = await RunDotnetAsync(
            [
                "pack",
                minPluginCsproj,
                "-c", "Release",
                "-o", packedPluginsDir,
                "--configfile", nugetConfigPath,
                $"-p:DotRackSdkVersion={testVersion}",
                "-m:1",
                "-nr:false",
            ],
            samplePluginDir).ConfigureAwait(false);
        Assert.True(packMinRes.ExitCode == 0, $"MinimalPlugin pack failed:\n{packMinRes.CombinedOutput}");
        MinimalPluginNupkgPath = Path.Combine(packedPluginsDir, "DotRack.Samples.MinimalPlugin.1.0.0.nupkg");
        Assert.True(File.Exists(MinimalPluginNupkgPath));

        // 4. Build WhiteLabelHost (dual target net8.0;net10.0) using the local DotRack.Core + DotRack.Plugins packages
        var whiteLabelCsproj = Path.Combine(sampleHostDir, "WhiteLabelHost.csproj");
        var buildHostRes = await RunDotnetAsync(
            [
                "build",
                whiteLabelCsproj,
                "-c", "Release",
                "--configfile", nugetConfigPath,
                $"-p:DotRackPackageVersion={testVersion}",
                "-m:1",
                "-nr:false",
            ],
            sampleHostDir).ConfigureAwait(false);
        Assert.True(buildHostRes.ExitCode == 0, $"WhiteLabelHost build failed:\n{buildHostRes.CombinedOutput}");

        var tfm =
#if NET10_0_OR_GREATER
            "net10.0";
#else
            "net8.0";
#endif
        WhiteLabelHostDllPath = Path.Combine(sampleHostDir, "bin", "Release", tfm, "acme.dll");
        Assert.True(File.Exists(WhiteLabelHostDllPath), $"Expected '{WhiteLabelHostDllPath}' to exist.");
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_workspaceRoot))
        {
            try
            {
                Directory.Delete(_workspaceRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort temp cleanup.
            }
        }

        return Task.CompletedTask;
    }

    private static async Task<FileStream> AcquirePackLockAsync()
    {
        var lockPath = Path.Combine(Path.GetTempPath(), "dotrack-sdk-pack-fixture.lock");
        var deadline = DateTimeOffset.UtcNow.AddMinutes(4);

        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    private static void CopyTopLevelFiles(string sourceDir, string destinationDir)
    {
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static async Task<(int ExitCode, string CombinedOutput)> RunDotnetAsync(
        IReadOnlyList<string> args,
        string workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch dotnet.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already exited.
            }

            throw new TimeoutException($"Timed out after 5 minutes running: dotnet {string.Join(' ', args)}", ex);
        }
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, string.IsNullOrEmpty(stderr) ? stdout : $"{stdout}\n{stderr}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotRack.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate DotRack.sln above test output directory.");
    }
}
