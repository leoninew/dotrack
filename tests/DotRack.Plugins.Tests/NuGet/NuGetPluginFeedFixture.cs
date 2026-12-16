using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DotRack.Plugins.Tests.Sdk;
using Xunit;

namespace DotRack.Plugins.Tests.NuGet;

/// <summary>
/// Shared fixture that packs genuine multi-version DotRack plugin packages (<c>1.0.0</c>, <c>1.1.0</c>,
/// <c>1.2.0-beta.1</c>, <c>2.0.0</c>, plus a tampered <c>2.0.0</c>) in an isolated temp workspace
/// so <c>tests/TestPlugins/</c> remains completely free of <c>bin</c>/<c>obj</c> residue.
/// </summary>
public sealed class NuGetPluginFeedFixture : IAsyncLifetime
{
    private readonly SdkLocalFeedFixture _sdkFixture = new();
    private readonly string _workRoot = Path.Combine(
        Path.GetTempPath(),
        $"dotrack-t09-feed-{Guid.NewGuid():N}");

    public string BasicV100Nupkg { get; private set; } = string.Empty;

    public string BasicV110Nupkg { get; private set; } = string.Empty;

    public string BasicV120Beta1Nupkg { get; private set; } = string.Empty;

    public string BasicV200TamperedNupkg { get; private set; } = string.Empty;

    public string RefitV120Beta1Nupkg { get; private set; } = string.Empty;

    public string RefitBuildDir { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_workRoot);
        await _sdkFixture.InitializeAsync().ConfigureAwait(false);

        // 1. Pack BasicTestPlugin v1.0.0 & RefitAndConflictPlugin v1.2.0-beta.1 via existing SDK fixture
        var basic100 = await _sdkFixture
            .PackTestPluginAsync("BasicTestPlugin", "DotRack.TestPlugins.Basic.1.0.0.nupkg")
            .ConfigureAwait(false);
        Assert.True(basic100.ExitCode == 0, $"Failed to pack Basic 1.0.0:\n{basic100.CombinedOutput}");
        BasicV100Nupkg = basic100.NupkgPath;

        var currentTfm =
#if NET10_0
            "net10.0";
#else
            "net8.0";
#endif
        var refitBeta = await _sdkFixture
            .PackTestPluginAsync("RefitAndConflictPlugin", "DotRack.TestPlugins.RefitAndConflict.1.2.0-beta.1.nupkg")
            .ConfigureAwait(false);
        Assert.True(refitBeta.ExitCode == 0, $"Failed to pack Refit 1.2.0-beta.1:\n{refitBeta.CombinedOutput}");
        RefitV120Beta1Nupkg = refitBeta.NupkgPath;
        RefitBuildDir = Path.Combine(refitBeta.ProjectDirectory, "bin", "Release", currentTfm);

        // 2. Pack additional genuine SemVer2 versions of BasicTestPlugin using the same temp project copy
        var nugetConfigPath = Path.GetFullPath(Path.Combine(basic100.ProjectDirectory, "..", "..", "nuget.config"));
        var csprojPath = Path.Combine(basic100.ProjectDirectory, "BasicTestPlugin.csproj");

        BasicV110Nupkg = await PackVersionAsync(csprojPath, basic100.ProjectDirectory, nugetConfigPath, "1.1.0").ConfigureAwait(false);
        BasicV120Beta1Nupkg = await PackVersionAsync(csprojPath, basic100.ProjectDirectory, nugetConfigPath, "1.2.0-beta.1").ConfigureAwait(false);
        var cleanV200 = await PackVersionAsync(csprojPath, basic100.ProjectDirectory, nugetConfigPath, "2.0.0").ConfigureAwait(false);

        // 3. Produce a tampered 2.0.0 .nupkg (valid nuspec/manifest version 2.0.0, corrupted payload DLL byte -> SHA-256 mismatch)
        BasicV200TamperedNupkg = CreateTamperedCopy(cleanV200, Path.Combine(_workRoot, "DotRack.TestPlugins.Basic.2.0.0.tampered.nupkg"));
    }

    public async Task DisposeAsync()
    {
        await _sdkFixture.DisposeAsync().ConfigureAwait(false);

        if (Directory.Exists(_workRoot))
        {
            try
            {
                Directory.Delete(_workRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup.
            }
        }
    }

    private async Task<string> PackVersionAsync(
        string csprojPath,
        string workingDirectory,
        string nugetConfigPath,
        string version)
    {
        var outDir = Path.Combine(_workRoot, $"pack-{version}");
        Directory.CreateDirectory(outDir);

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

        string[] args =
        [
            "pack",
            csprojPath,
            "-c", "Release",
            "-o", outDir,
            $"--configfile", nugetConfigPath,
            $"-p:Version={version}",
            "-nr:false",
        ];

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch dotnet pack.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        Assert.True(process.ExitCode == 0, $"dotnet pack -p:Version={version} failed:\n{stdout}\n{stderr}");

        var expectedPath = Path.Combine(outDir, $"DotRack.TestPlugins.Basic.{version}.nupkg");
        Assert.True(File.Exists(expectedPath), $"Expected packed file '{expectedPath}' was not produced.");
        return expectedPath;
    }

    private static string CreateTamperedCopy(string originalNupkg, string tamperedPath)
    {
        File.Copy(originalNupkg, tamperedPath, overwrite: true);
        using var archive = ZipFile.Open(tamperedPath, ZipArchiveMode.Update);
        var targetEntry = archive.Entries.First(static e =>
            e.FullName.EndsWith("BasicTestPlugin.dll", StringComparison.OrdinalIgnoreCase));

        byte[] content;
        using (var readStream = targetEntry.Open())
        using (var ms = new MemoryStream())
        {
            readStream.CopyTo(ms);
            content = ms.ToArray();
        }

        content[^1] ^= 0xFF;
        targetEntry.Delete();

        var replacement = archive.CreateEntry(targetEntry.FullName);
        using (var writeStream = replacement.Open())
        {
            writeStream.Write(content, 0, content.Length);
        }

        return tamperedPath;
    }
}
