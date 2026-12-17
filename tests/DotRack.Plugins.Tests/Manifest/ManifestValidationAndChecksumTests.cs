using DotRack.Abstractions.Host;
using DotRack.Plugins.Manifest;
using Xunit;

namespace DotRack.Plugins.Tests.Manifest;

public sealed class ManifestValidationAndChecksumTests : IDisposable
{
    private readonly string _tempDir;

    public ManifestValidationAndChecksumTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dotrack-manifest-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SharedContractWhitelist_MatchesExactFiveHostSharedAssemblies()
    {
        Assert.Equal(5, SharedContractWhitelist.AssemblyNames.Count);
        Assert.True(SharedContractWhitelist.IsShared("DotRack.Abstractions"));
        Assert.True(SharedContractWhitelist.IsShared("DotRack.Abstractions.dll"));
        Assert.True(SharedContractWhitelist.IsShared("Microsoft.Extensions.DependencyInjection.Abstractions"));
        Assert.True(SharedContractWhitelist.IsShared("Microsoft.Extensions.Configuration.Abstractions.dll"));
        Assert.True(SharedContractWhitelist.IsShared("Microsoft.Extensions.Logging.Abstractions"));
        Assert.True(SharedContractWhitelist.IsShared("Microsoft.Extensions.Primitives"));

        Assert.False(SharedContractWhitelist.IsShared("DotRack.Core"));
        Assert.False(SharedContractWhitelist.IsShared("Refit"));
        Assert.False(SharedContractWhitelist.IsShared("Newtonsoft.Json"));
        Assert.False(SharedContractWhitelist.IsShared("Microsoft.Extensions.Http"));
    }

    [Fact]
    public void SerializerAndValidator_RoundTripValidSchemaV1Manifest()
    {
        var manifest = CreateValidManifest();
        var json = PluginManifestSerializer.Serialize(manifest);
        var roundTripped = PluginManifestSerializer.Deserialize(json);

        var result = ManifestValidator.Validate(
            roundTripped,
            hostApiVersion: HostApiVersion.Current,
            expectedPackageId: "Acme.Tools.Sample",
            expectedPackageVersion: "1.2.0-beta.1");

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.False(result.IsIncompatibleApi);
        Assert.Equal("Acme.Tools.Sample", roundTripped.Id);
        Assert.Equal("1.2.0-beta.1", roundTripped.Version);
        Assert.Equal(2, roundTripped.Targets.Count);
        Assert.Single(roundTripped.Commands);
    }

    [Fact]
    public void Validator_RejectsBadSchemaPathsApiVersionNuspecMismatchAndDuplicateCommands()
    {
        // Incompatible 0.x API version
        var badApi = CreateValidManifest();
        badApi.HostApiVersion = "0.2";
        var apiResult = ManifestValidator.Validate(badApi, hostApiVersion: new HostApiVersion(0, 1));
        Assert.False(apiResult.IsValid);
        Assert.True(apiResult.IsIncompatibleApi);

        // SemVer 1.x compatibility: 1.2 host accepts 1.0 plugin, rejects 1.3 plugin
        var v10 = CreateValidManifest();
        v10.HostApiVersion = "1.0";
        Assert.True(ManifestValidator.Validate(v10, hostApiVersion: new HostApiVersion(1, 2)).IsValid);

        var v13 = CreateValidManifest();
        v13.HostApiVersion = "1.3";
        var v13Res = ManifestValidator.Validate(v13, hostApiVersion: new HostApiVersion(1, 2));
        Assert.False(v13Res.IsValid);
        Assert.True(v13Res.IsIncompatibleApi);

        // Unsafe paths (traversal, backslash, rooted)
        var badPaths = CreateValidManifest();
        badPaths.Targets["net8.0"].Assembly = @"dotrack\net8.0\Sample.dll";
        badPaths.Targets["net8.0"].DepsFile = "../escape.deps.json";
        badPaths.Targets["net10.0"].Assembly = "/etc/passwd";
        var pathRes = ManifestValidator.Validate(badPaths);
        Assert.False(pathRes.IsValid);
        Assert.True(pathRes.Errors.Count >= 3);

        // Nuspec id/version mismatch
        var mismatchRes = ManifestValidator.Validate(
            CreateValidManifest(),
            expectedPackageId: "Other.Id",
            expectedPackageVersion: "2.0.0");
        Assert.False(mismatchRes.IsValid);
        Assert.Contains(mismatchRes.Errors, e => e.Contains("package id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(mismatchRes.Errors, e => e.Contains("package version", StringComparison.OrdinalIgnoreCase));

        // Duplicate top-level command names/aliases
        var dupCmds = CreateValidManifest();
        dupCmds.Commands =
        [
            new PluginCommandEntry { Name = "deploy", Aliases = ["dep"] },
            new PluginCommandEntry { Name = "dep" },
        ];
        var dupRes = ManifestValidator.Validate(dupCmds);
        Assert.False(dupRes.IsValid);
        Assert.Contains(dupRes.Errors, e => e.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PayloadChecksumCalculator_IsDeterministicAndDetectsTampering()
    {
        var net8Dir = Path.Combine(_tempDir, "dotrack", "net8.0");
        Directory.CreateDirectory(net8Dir);

        var asmPath = Path.Combine(net8Dir, "Sample.dll");
        var depsPath = Path.Combine(net8Dir, "Sample.deps.json");
        File.WriteAllText(asmPath, "binary-assembly-v1");
        File.WriteAllText(depsPath, "{ \"runtimeTarget\": {} }");

        var asmHash = PayloadChecksumCalculator.ComputeFileSha256(asmPath);
        var filesHash1 = PayloadChecksumCalculator.ComputeDirectoryFilesHash(_tempDir);

        var manifest = CreateValidManifest();
        manifest.Targets.Clear();
        manifest.Targets["net8.0"] = new PluginTargetEntry
        {
            Assembly = "dotrack/net8.0/Sample.dll",
            DepsFile = "dotrack/net8.0/Sample.deps.json",
            EntryType = "Sample.Plugin",
            Sha256 = asmHash,
        };
        manifest.Checksum = new PluginChecksum
        {
            Algorithm = PluginChecksum.Sha256Algorithm,
            FilesHash = filesHash1,
        };

        // Writing dotrack-plugin.json itself must NOT alter filesHash
        PluginManifestSerializer.SaveToFile(Path.Combine(_tempDir, PluginManifest.FileName), manifest);
        Assert.Equal(filesHash1, PayloadChecksumCalculator.ComputeDirectoryFilesHash(_tempDir));
        Assert.True(PayloadChecksumCalculator.VerifyDirectoryIntegrity(_tempDir, manifest, out var okErr), okErr);

        // Tampering with dependency file must fail aggregate filesHash verification
        File.WriteAllText(depsPath, "{ \"tampered\": true }");
        Assert.False(PayloadChecksumCalculator.VerifyDirectoryIntegrity(_tempDir, manifest, out var depsErr));
        Assert.Contains("filesHash mismatch", depsErr, StringComparison.OrdinalIgnoreCase);

        // Tampering with assembly must fail target SHA-256 verification
        File.WriteAllText(asmPath, "tampered-binary");
        Assert.False(PayloadChecksumCalculator.VerifyDirectoryIntegrity(_tempDir, manifest, out var asmErr));
        Assert.Contains("SHA-256 mismatch", asmErr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TargetFrameworkSelector_ImplementsNet10FallbackAndNet8StrictRejection()
    {
        var dual = CreateValidManifest();

        var net10OnDual = TargetFrameworkSelector.Select(dual, "net10.0");
        Assert.True(net10OnDual.IsSuccess);
        Assert.Equal("net10.0", net10OnDual.SelectedTargetFramework);

        var net8OnDual = TargetFrameworkSelector.Select(dual, "net8.0");
        Assert.True(net8OnDual.IsSuccess);
        Assert.Equal("net8.0", net8OnDual.SelectedTargetFramework);

        // net8.0-only plugin: net10.0 host falls back cleanly to net8.0
        var net8Only = CreateValidManifest();
        net8Only.Targets.Remove("net10.0");
        var net10Fallback = TargetFrameworkSelector.Select(net8Only, "net10.0");
        Assert.True(net10Fallback.IsSuccess);
        Assert.Equal("net8.0", net10Fallback.SelectedTargetFramework);

        // net10.0-only plugin: net8.0 host rejects with clear .NET 10 diagnostic
        var net10Only = CreateValidManifest();
        net10Only.Targets.Remove("net8.0");
        var net8Rejected = TargetFrameworkSelector.Select(net10Only, "net8.0");
        Assert.False(net8Rejected.IsSuccess);
        Assert.Contains(".NET 10", net8Rejected.ErrorMessage, StringComparison.Ordinal);
    }

    private static PluginManifest CreateValidManifest()
    {
        var fakeSha = new string('a', 64);
        return new PluginManifest
        {
            SchemaVersion = 1,
            Id = "Acme.Tools.Sample",
            Version = "1.2.0-beta.1",
            DisplayName = "Sample Plugin",
            Description = "Sample description.",
            Authors = ["Acme Team"],
            HostApiVersion = HostApiVersion.CurrentVersionString,
            MinHostVersion = "0.0.2",
            Targets = new Dictionary<string, PluginTargetEntry>(StringComparer.OrdinalIgnoreCase)
            {
                ["net8.0"] = new()
                {
                    Assembly = "dotrack/net8.0/Acme.Tools.Sample.dll",
                    DepsFile = "dotrack/net8.0/Acme.Tools.Sample.deps.json",
                    EntryType = "Acme.Tools.Sample.Entry",
                    Sha256 = fakeSha,
                },
                ["net10.0"] = new()
                {
                    Assembly = "dotrack/net10.0/Acme.Tools.Sample.dll",
                    DepsFile = "dotrack/net10.0/Acme.Tools.Sample.deps.json",
                    EntryType = "Acme.Tools.Sample.Entry",
                    Sha256 = fakeSha,
                },
            },
            Commands =
            [
                new PluginCommandEntry
                {
                    Name = "deploy",
                    Aliases = ["dep"],
                    Description = "Deploy artifacts.",
                },
            ],
            Checksum = new PluginChecksum
            {
                Algorithm = PluginChecksum.Sha256Algorithm,
                FilesHash = fakeSha,
            },
        };
    }
}
