using System.Collections;
using Dotrack.Core.Parsing;
using Microsoft.Extensions.Configuration;

namespace Dotrack.Core.Configuration;

/// <summary>
/// Loads and merges the 6 Dotrack configuration layers in deterministic low-to-high precedence order:
/// <c>Default</c> -> <c>BundledDefault</c> -> <c>BaseConfig</c> -> <c>ActiveProfile</c> -> <c>Environment</c> -> <c>CommandLine</c>.
/// </summary>
public static class LayeredConfigurationLoader
{
    /// <summary>Default active profile name when unspecified.</summary>
    public const string DefaultProfileName = "default";

    /// <summary>Canonical key for the active profile setting.</summary>
    public const string ActiveProfileKey = "activeProfile";

    /// <summary>Canonical key for output format setting.</summary>
    public const string OutputFormatKey = "output:format";

    /// <summary>Canonical key for verbose diagnostic setting.</summary>
    public const string VerboseKey = "verbose";

    /// <summary>Canonical key for minimum stderr logging level (<c>Trace</c>..<c>None</c>).</summary>
    public const string LoggingLevelKey = "logging:level";

    /// <summary>Canonical file name for the bundled default configuration file inside <c>bundledDefaultsDirectory</c>.</summary>
    public const string BundledConfigFileName = "config.json";

    /// <summary>Provenance label for keys supplied by <c>&lt;bundledDefaultsDirectory&gt;/config.json</c>.</summary>
    public const string BundledDefaultSource = "BundledDefault";

    /// <summary>
    /// Loads and merges all 6 configuration layers with per-key provenance tracking.
    /// </summary>
    /// <param name="paths">The resolved host paths.</param>
    /// <param name="stage0">The Stage 0 CLI/environment parse result.</param>
    /// <param name="environmentVariablePrefix">The host environment variable prefix (for example, <c>"DOTRACK_"</c>).</param>
    /// <param name="defaults">Optional custom host default key-value pairs.</param>
    /// <param name="getAllEnvironmentVariables">Optional injectable environment map for isolated testing.</param>
    /// <param name="bundledDefaultsDirectory">Optional directory containing a bundled <c>config.json</c> loaded as <c>BundledDefault</c>.</param>
    /// <returns>The merged <see cref="LayeredConfigurationSnapshot"/>.</returns>
    public static LayeredConfigurationSnapshot Load(
        ResolvedHostPaths paths,
        Stage0ParseResult stage0,
        string environmentVariablePrefix = "DOTRACK_",
        IReadOnlyDictionary<string, string>? defaults = null,
        Func<IDictionary<string, string?>>? getAllEnvironmentVariables = null,
        string? bundledDefaultsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(stage0);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentVariablePrefix);

        var prefix = environmentVariablePrefix.EndsWith('_')
            ? environmentVariablePrefix
            : $"{environmentVariablePrefix}_";

        var entries = new Dictionary<string, ConfigEntry>(StringComparer.OrdinalIgnoreCase);

        // Layer 1: Defaults
        ApplyEntry(entries, OutputFormatKey, "text", "Default");
        ApplyEntry(entries, ActiveProfileKey, DefaultProfileName, "Default");

        if (defaults is not null)
        {
            foreach (var (rawKey, value) in defaults)
            {
                var key = ConfigKeyNormalizer.NormalizeKey(rawKey);
                ApplyEntry(entries, key, value, "Default");
            }
        }

        // Layer 1.5: Bundled Defaults (<bundledDefaultsDirectory>/config.json)
        Dictionary<string, string>? bundledConfigValues = null;
        if (!string.IsNullOrWhiteSpace(bundledDefaultsDirectory))
        {
            var bundledConfigPath = Path.Combine(bundledDefaultsDirectory.Trim(), BundledConfigFileName);
            bundledConfigValues = JsonConfigFileStore.LoadFlattened(bundledConfigPath);
            foreach (var (key, value) in bundledConfigValues)
            {
                ApplyEntry(entries, key, value, BundledDefaultSource);
            }
        }

        // Layer 2: Base Config (<ConfigDir>/config.json)
        var baseConfigValues = JsonConfigFileStore.LoadFlattened(paths.BaseConfigFilePath);
        foreach (var (key, value) in baseConfigValues)
        {
            ApplyEntry(entries, key, value, "BaseConfig");
        }

        // Resolve Active Profile precedence: --profile > <PREFIX>PROFILE > config.json activeProfile > bundled activeProfile > "default"
        var allEnv = ReadEnvironmentMap(getAllEnvironmentVariables);
        var (activeProfile, activeProfileSource) = ResolveActiveProfile(
            stage0,
            allEnv,
            prefix,
            baseConfigValues,
            bundledConfigValues);

        // Layer 3: Active Profile (<ConfigDir>/profiles/<profile>.json)
        var profilePath = paths.GetProfileConfigFilePath(activeProfile);
        var profileValues = JsonConfigFileStore.LoadFlattened(profilePath);
        var profileSource = $"Profile:{activeProfile}";
        foreach (var (key, value) in profileValues)
        {
            ApplyEntry(entries, key, value, profileSource);
        }

        // Layer 4: Environment Variables (<PREFIX>_*, "__" mapped to ":")
        ApplyEnvironmentLayer(entries, allEnv, prefix);

        // Reflect resolved active profile before Layer 5 CLI override
        ApplyEntry(entries, ActiveProfileKey, activeProfile, activeProfileSource);

        // Layer 5: CLI Global Options
        if (stage0.HasCliProfile && !string.IsNullOrWhiteSpace(stage0.Profile))
        {
            ApplyEntry(entries, ActiveProfileKey, stage0.Profile, "CommandLine");
        }

        if (stage0.HasCliOutputFormat && stage0.OutputFormat.HasValue)
        {
            var formatValue = stage0.OutputFormat.Value == Abstractions.Output.OutputFormat.Json ? "json" : "text";
            ApplyEntry(entries, OutputFormatKey, formatValue, "CommandLine");
        }

        if (stage0.HasCliVerbose)
        {
            ApplyEntry(entries, VerboseKey, stage0.IsVerbose ? "true" : "false", "CommandLine");
        }

        // Build standard Microsoft.Extensions.Configuration IConfigurationRoot from merged entries
        var inMemoryPairs = entries.Values
            .Select(static e => new KeyValuePair<string, string?>(e.Key, e.Value))
            .ToList();

        var configurationRoot = new ConfigurationBuilder()
            .AddInMemoryCollection(inMemoryPairs)
            .Build();

        return new LayeredConfigurationSnapshot(
            activeProfile,
            activeProfileSource,
            entries,
            configurationRoot);
    }

    private static (string Profile, string Source) ResolveActiveProfile(
        Stage0ParseResult stage0,
        IDictionary<string, string?> allEnv,
        string prefix,
        Dictionary<string, string> baseConfigValues,
        Dictionary<string, string>? bundledConfigValues)
    {
        if (stage0.HasCliProfile && !string.IsNullOrWhiteSpace(stage0.Profile))
        {
            return (ConfigKeyNormalizer.ValidateProfileName(stage0.Profile), "CommandLine");
        }

        var profileEnvName = $"{prefix}PROFILE";
        if (TryGetEnvIgnoreCase(allEnv, profileEnvName, out var actualEnvKey, out var envProfile) &&
            !string.IsNullOrWhiteSpace(envProfile))
        {
            return (ConfigKeyNormalizer.ValidateProfileName(envProfile), $"Environment:{actualEnvKey}");
        }

        if (baseConfigValues.TryGetValue(ActiveProfileKey, out var baseProfile) &&
            !string.IsNullOrWhiteSpace(baseProfile))
        {
            return (ConfigKeyNormalizer.ValidateProfileName(baseProfile), "BaseConfig");
        }

        if (bundledConfigValues is not null &&
            bundledConfigValues.TryGetValue(ActiveProfileKey, out var bundledProfile) &&
            !string.IsNullOrWhiteSpace(bundledProfile))
        {
            return (ConfigKeyNormalizer.ValidateProfileName(bundledProfile), BundledDefaultSource);
        }

        return (DefaultProfileName, "Default");
    }

    private static void ApplyEnvironmentLayer(
        Dictionary<string, ConfigEntry> entries,
        IDictionary<string, string?> allEnv,
        string prefix)
    {
        var matching = allEnv
            .Where(kvp =>
                kvp.Value is not null &&
                kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.Length > prefix.Length)
            .OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var homeKey = $"{prefix}HOME";
        var noPluginKey = $"{prefix}NO_PLUGIN";
        var outputAliasKey = $"{prefix}OUTPUT";
        var profileAliasKey = $"{prefix}PROFILE";
        var verboseAliasKey = $"{prefix}VERBOSE";

        // Apply shorthand <PREFIX>OUTPUT first so explicit <PREFIX>OUTPUT__FORMAT takes precedence if both exist.
        foreach (var (envName, envValue) in matching)
        {
            if (string.Equals(envName, outputAliasKey, StringComparison.OrdinalIgnoreCase) &&
                Stage0ArgumentParser.TryParseOutputFormat(envValue, out var parsedFormat))
            {
                var formatText = parsedFormat == Abstractions.Output.OutputFormat.Json ? "json" : "text";
                ApplyEntry(entries, OutputFormatKey, formatText, $"Environment:{envName}");
            }
        }

        foreach (var (envName, envValue) in matching)
        {
            if (string.Equals(envName, homeKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(envName, noPluginKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(envName, outputAliasKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(envName, profileAliasKey, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(envValue))
                {
                    ApplyEntry(entries, ActiveProfileKey, envValue.Trim(), $"Environment:{envName}");
                }

                continue;
            }

            if (string.Equals(envName, verboseAliasKey, StringComparison.OrdinalIgnoreCase))
            {
                ApplyEntry(
                    entries,
                    VerboseKey,
                    Stage0ArgumentParser.ParseTruthy(envValue) ? "true" : "false",
                    $"Environment:{envName}");
                continue;
            }

            var suffix = envName[prefix.Length..];
            var normalizedKey = NormalizeEnvironmentSuffix(suffix);
            if (normalizedKey is not null)
            {
                ApplyEntry(entries, normalizedKey, envValue!, $"Environment:{envName}");
            }
        }
    }

    private static string? NormalizeEnvironmentSuffix(string suffix)
    {
        var replaced = suffix.Replace("__", ":", StringComparison.Ordinal);
        var segments = replaced.Split(':');
        if (segments.Any(static s => string.IsNullOrWhiteSpace(s)))
        {
            return null;
        }

        return string.Join(':', segments.Select(static s => s.Trim().ToLowerInvariant()));
    }

    private static void ApplyEntry(
        Dictionary<string, ConfigEntry> entries,
        string key,
        string value,
        string source)
    {
        // Preserve existing canonical key casing when updating an existing key (e.g., activeProfile / output:format).
        var canonicalKey = entries.TryGetValue(key, out var existing) ? existing.Key : key;
        entries[canonicalKey] = new ConfigEntry(canonicalKey, value, source);
    }

    private static IDictionary<string, string?> ReadEnvironmentMap(
        Func<IDictionary<string, string?>>? getAllEnvironmentVariables)
    {
        if (getAllEnvironmentVariables is not null)
        {
            return getAllEnvironmentVariables();
        }

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                map[key] = entry.Value as string;
            }
        }

        return map;
    }

    private static bool TryGetEnvIgnoreCase(
        IDictionary<string, string?> env,
        string key,
        out string matchedKey,
        out string? value)
    {
        foreach (var kvp in env)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                matchedKey = kvp.Key;
                value = kvp.Value;
                return true;
            }
        }

        matchedKey = key;
        value = null;
        return false;
    }
}
