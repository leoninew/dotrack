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

    [Fact]
    public void Load_BundledDefaultLayer_SitsBetweenDefaultAndBaseConfig_AndHandlesMissingAndCorruptFiles()
    {
        var paths = HostPathsResolver.Resolve(explicitHomeDirectory: _tempRoot);
        var bundledDir = Path.Combine(_tempRoot, "bundled-defaults");
        var emptyEnv = new Dictionary<string, string?>();

        // Missing bundled defaults directory/file is silently skipped.
        var missingSnap = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse([], static _ => null),
            defaults: new Dictionary<string, string> { ["k:default"] = "def" },
            getAllEnvironmentVariables: () => emptyEnv,
            bundledDefaultsDirectory: bundledDir);
        AssertEntry(missingSnap, "k:default", "def", "Default");
        Assert.Equal("default", missingSnap.ActiveProfile);

        // Bundled defaults override Default, are overridden by BaseConfig -> Profile -> Env -> CLI.
        Directory.CreateDirectory(bundledDir);
        JsonConfigFileStore.SetValues(Path.Combine(bundledDir, "config.json"), new Dictionary<string, string>
        {
            ["activeProfile"] = "portable",
            ["k:default"] = "from-bundled",
            ["k:bundledOnly"] = "bundled-val",
            ["k:baseOverride"] = "from-bundled",
        });

        var bundledOnlySnap = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse([], static _ => null),
            defaults: new Dictionary<string, string> { ["k:default"] = "def" },
            getAllEnvironmentVariables: () => emptyEnv,
            bundledDefaultsDirectory: bundledDir);
        AssertEntry(bundledOnlySnap, "k:default", "from-bundled", "BundledDefault");
        AssertEntry(bundledOnlySnap, "k:bundledOnly", "bundled-val", "BundledDefault");
        Assert.Equal("portable", bundledOnlySnap.ActiveProfile);
        Assert.Equal("BundledDefault", bundledOnlySnap.ActiveProfileSource);

        // BaseConfig overrides BundledDefault including activeProfile.
        JsonConfigFileStore.SetValues(paths.BaseConfigFilePath, new Dictionary<string, string>
        {
            ["activeProfile"] = "user-profile",
            ["k:baseOverride"] = "from-base",
        });
        var overriddenSnap = LayeredConfigurationLoader.Load(
            paths,
            Stage0ArgumentParser.Parse([], static _ => null),
            defaults: new Dictionary<string, string> { ["k:default"] = "def" },
            getAllEnvironmentVariables: () => emptyEnv,
            bundledDefaultsDirectory: bundledDir);
        AssertEntry(overriddenSnap, "k:baseOverride", "from-base", "BaseConfig");
        AssertEntry(overriddenSnap, "k:bundledOnly", "bundled-val", "BundledDefault");
        Assert.Equal("user-profile", overriddenSnap.ActiveProfile);
        Assert.Equal("BaseConfig", overriddenSnap.ActiveProfileSource);

        // Malformed bundled defaults/config.json throws ConfigurationFileException.
        File.WriteAllText(Path.Combine(bundledDir, "config.json"), "{ not-json ");
        var corruptEx = Assert.Throws<ConfigurationFileException>(() =>
            LayeredConfigurationLoader.Load(
                paths,
                Stage0ArgumentParser.Parse([], static _ => null),
                getAllEnvironmentVariables: () => emptyEnv,
                bundledDefaultsDirectory: bundledDir));
        Assert.Equal(Path.Combine(bundledDir, "config.json"), corruptEx.FilePath);
    }

    [Fact]
    public async Task DotrackHostBuilder_UseBundledDefaultsDirectory_AppliesInConfigListAndCanBeDisabled()
    {
        var bundledDir = Path.Combine(_tempRoot, "app-defaults");
        Directory.CreateDirectory(bundledDir);
        JsonConfigFileStore.SetValues(Path.Combine(bundledDir, "config.json"), new Dictionary<string, string>
        {
            ["sample:endpoint"] = "https://bundled.example.invalid",
        });

        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await new Dotrack.Core.Hosting.DotrackHostBuilder()
                .UseHomeDirectory(_tempRoot)
                .UseBundledDefaultsDirectory(bundledDir)
                .UseStandardOutput(stdout)
                .UseStandardError(stderr)
                .RunAsync(["config", "list", "--show-source", "--output", "json"]);

            Assert.Equal(ExitCodes.Success, code);
            Assert.Empty(stderr.ToString());
            using var doc = System.Text.Json.JsonDocument.Parse(stdout.ToString());
            var entry = doc.RootElement.GetProperty("entries").EnumerateArray()
                .Single(e => e.GetProperty("key").GetString() == "sample:endpoint");
            Assert.Equal("https://bundled.example.invalid", entry.GetProperty("value").GetString());
            Assert.Equal("BundledDefault", entry.GetProperty("source").GetString());
        }

        // Passing null disables bundled defaults loading.
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await new Dotrack.Core.Hosting.DotrackHostBuilder()
                .UseHomeDirectory(_tempRoot)
                .UseBundledDefaultsDirectory(null)
                .UseStandardOutput(stdout)
                .UseStandardError(stderr)
                .RunAsync(["config", "list", "--show-source", "--output", "json"]);

            Assert.Equal(ExitCodes.Success, code);
            using var doc = System.Text.Json.JsonDocument.Parse(stdout.ToString());
            Assert.DoesNotContain(
                doc.RootElement.GetProperty("entries").EnumerateArray(),
                e => e.GetProperty("key").GetString() == "sample:endpoint");
        }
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
