using Dotrack.Abstractions.Commands;
using Dotrack.Core.Configuration;
using Dotrack.Core.Parsing;
using Xunit;

namespace Dotrack.Core.Tests.Configuration;

public sealed class LayeredConfigurationTests : IDisposable
{
    private readonly string _tempRoot;

    public LayeredConfigurationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"dotrack-cfg-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Load_MergesAllFiveLayersInStrictPrecedenceWithExactSourceTracking()
    {
        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: _tempRoot);

        // Layer 2: Base config.json
        JsonConfigFileStore.SetValues(paths.BaseConfigFilePath, new Dictionary<string, string>
        {
            ["activeProfile"] = "staging",
            ["shared:key"] = "from-base",
            ["base:only"] = "base-val",
            ["output:format"] = "text",
            ["env:target"] = "from-base",
        });

        // Layer 3: Active profile profiles/staging.json
        JsonConfigFileStore.SetValues(paths.GetProfileConfigFilePath("staging"), new Dictionary<string, string>
        {
            ["shared:key"] = "from-profile",
            ["env:target"] = "from-profile",
            ["profile:only"] = "staging-val",
        });

        // Layer 4: Environment variables (DOTRACK_*, __ -> :)
        var env = new Dictionary<string, string?>
        {
            ["DOTRACK_ENV__TARGET"] = "from-env",
            ["DOTRACK_OUTPUT__FORMAT"] = "text",
        };

        // Layer 5: CLI global options (--output json, --verbose)
        var stage0 = Stage0ArgumentParser.Parse(
            ["config", "list", "--output", "json", "--verbose"],
            key => env.TryGetValue(key, out var val) ? val : null);

        var snapshot = LayeredConfigurationLoader.Load(
            paths,
            stage0,
            defaults: new Dictionary<string, string>
            {
                ["default:only"] = "def-val",
                ["shared:key"] = "from-default",
            },
            getAllEnvironmentVariables: () => env);

        Assert.Equal("staging", snapshot.ActiveProfile);
        Assert.Equal("BaseConfig", snapshot.ActiveProfileSource);

        // Layer 1 (Default)
        AssertEntry(snapshot, "default:only", "def-val", "Default");

        // Layer 2 (BaseConfig)
        AssertEntry(snapshot, "base:only", "base-val", "BaseConfig");

        // Layer 3 (Profile overrides Base & Default)
        AssertEntry(snapshot, "shared:key", "from-profile", "Profile:staging");
        AssertEntry(snapshot, "profile:only", "staging-val", "Profile:staging");

        // Layer 4 (Env overrides Profile)
        AssertEntry(snapshot, "env:target", "from-env", "Environment:DOTRACK_ENV__TARGET");

        // Layer 5 (CLI overrides Env/Profile/Base/Default)
        AssertEntry(snapshot, "output:format", "json", "CommandLine");
        AssertEntry(snapshot, "verbose", "true", "CommandLine");

        // Standard Microsoft.Extensions.Configuration IConfigurationRoot matches merged values
        Assert.Equal("from-profile", snapshot.Configuration["shared:key"]);
        Assert.Equal("from-env", snapshot.Configuration["env:target"]);
        Assert.Equal("json", snapshot.Configuration["output:format"]);
    }

    [Fact]
    public void ActiveProfilePrecedence_FollowsCliOverEnvOverBaseOverDefault()
    {
        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: _tempRoot);
        var emptyEnv = new Dictionary<string, string?>();

        // 1. Default -> "default"
        var snapDefault = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse([], static _ => null),
            getAllEnvironmentVariables: () => emptyEnv);
        Assert.Equal("default", snapDefault.ActiveProfile);
        Assert.Equal("Default", snapDefault.ActiveProfileSource);

        // 2. Base config activeProfile -> "dev"
        JsonConfigFileStore.SetValues(paths.BaseConfigFilePath, new Dictionary<string, string>
        {
            ["activeProfile"] = "dev",
        });
        var snapBase = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse([], static _ => null),
            getAllEnvironmentVariables: () => emptyEnv);
        Assert.Equal("dev", snapBase.ActiveProfile);
        Assert.Equal("BaseConfig", snapBase.ActiveProfileSource);

        // 3. Env DOTRACK_PROFILE -> "staging"
        var envWithProfile = new Dictionary<string, string?> { ["DOTRACK_PROFILE"] = "staging" };
        var snapEnv = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse([], key => envWithProfile.TryGetValue(key, out var val) ? val : null),
            getAllEnvironmentVariables: () => envWithProfile);
        Assert.Equal("staging", snapEnv.ActiveProfile);
        Assert.Equal("Environment:DOTRACK_PROFILE", snapEnv.ActiveProfileSource);

        // 4. CLI --profile -> "prod"
        var snapCli = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse(["--profile", "prod"], key => envWithProfile.TryGetValue(key, out var val) ? val : null),
            getAllEnvironmentVariables: () => envWithProfile);
        Assert.Equal("prod", snapCli.ActiveProfile);
        Assert.Equal("CommandLine", snapCli.ActiveProfileSource);
    }

    [Fact]
    public void JsonConfigFileStore_EmptyMalformedAndNonObjectFiles_ThrowConfigurationFileException()
    {
        var emptyFile = Path.Combine(_tempRoot, "empty.json");
        File.WriteAllText(emptyFile, "   ");
        var emptyEx = Assert.Throws<ConfigurationFileException>(() => JsonConfigFileStore.LoadFlattened(emptyFile));
        Assert.Equal(emptyFile, emptyEx.FilePath);

        var corruptFile = Path.Combine(_tempRoot, "corrupt.json");
        File.WriteAllText(corruptFile, "{ \"a\": ");
        var corruptEx = Assert.Throws<ConfigurationFileException>(() => JsonConfigFileStore.LoadFlattened(corruptFile));
        Assert.Equal(corruptFile, corruptEx.FilePath);

        var arrayFile = Path.Combine(_tempRoot, "array.json");
        File.WriteAllText(arrayFile, "[1, 2, 3]");
        var arrayEx = Assert.Throws<ConfigurationFileException>(() => JsonConfigFileStore.LoadFlattened(arrayFile));
        Assert.Equal(arrayFile, arrayEx.FilePath);
    }

    [Fact]
    public void JsonConfigFileStore_AtomicSetUnsetAndReset_LeavesNoTempFilesAndPrunesEmptyObjects()
    {
        var filePath = Path.Combine(_tempRoot, "nested", "config.json");

        JsonConfigFileStore.SetValues(filePath, new Dictionary<string, string>
        {
            ["api__endpoint"] = "https://api.example.com",
            ["api:timeout"] = "30",
        });

        var loaded = JsonConfigFileStore.LoadFlattened(filePath);
        Assert.Equal("https://api.example.com", loaded["api:endpoint"]);
        Assert.Equal("30", loaded["api:timeout"]);

        // Ensure no leftover .tmp files exist in directory
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(filePath)!, "*.tmp"));

        Assert.True(JsonConfigFileStore.UnsetValue(filePath, "api:endpoint"));
        Assert.False(JsonConfigFileStore.UnsetValue(filePath, "api:missing"));
        Assert.True(JsonConfigFileStore.UnsetValue(filePath, "api:timeout"));

        var afterUnset = File.ReadAllText(filePath).Trim();
        Assert.Equal("{}", afterUnset);

        // Reset recovers even from a corrupted file
        File.WriteAllText(filePath, "{ invalid json");
        JsonConfigFileStore.Reset(filePath);
        Assert.Empty(JsonConfigFileStore.LoadFlattened(filePath));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("   ")]
    public void ValidateProfileName_RejectsTraversalAndIllegalNames(string invalidProfile)
    {
        Assert.Throws<CommandUsageException>(() => ConfigKeyNormalizer.ValidateProfileName(invalidProfile));
    }

    private static void AssertEntry(
        LayeredConfigurationSnapshot snapshot,
        string key,
        string expectedValue,
        string expectedSource)
    {
        Assert.True(snapshot.TryGet(key, out var entry), $"Expected key '{key}' to exist.");
        Assert.NotNull(entry);
        Assert.Equal(expectedValue, entry!.Value);
        Assert.Equal(expectedSource, entry.Source);
    }
}
