namespace DotRack.Core.Configuration;

/// <summary>
/// Resolves cross-platform DotRack host directories without any static <c>Assembly.GetEntryAssembly()</c> coupling.
/// </summary>
public static class HostPathsResolver
{
    /// <summary>
    /// Resolves host directories using explicit override, <c>&lt;PREFIX&gt;_HOME</c>, or OS platform standards.
    /// </summary>
    /// <param name="applicationDirectoryName">The application directory name (for example, <c>"dotrack"</c>).</param>
    /// <param name="environmentVariablePrefix">The environment variable prefix (for example, <c>"DOTRACK_"</c>).</param>
    /// <param name="getEnvironmentVariable">Optional injectable environment lookup.</param>
    /// <param name="platform">Optional target OS platform override (defaults to current OS).</param>
    /// <param name="getSpecialFolder">Optional injectable special-folder lookup for test isolation.</param>
    /// <param name="explicitHomeDirectory">Optional explicit home directory override (highest priority).</param>
    /// <returns>A <see cref="ResolvedHostPaths"/> instance with paths and provenance sources.</returns>
    public static ResolvedHostPaths Resolve(
        string applicationDirectoryName = "dotrack",
        string environmentVariablePrefix = "DOTRACK_",
        Func<string, string?>? getEnvironmentVariable = null,
        HostPlatform? platform = null,
        Func<Environment.SpecialFolder, string>? getSpecialFolder = null,
        string? explicitHomeDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectoryName);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentVariablePrefix);

        var appDir = applicationDirectoryName.Trim();
        var effectivePlatform = platform ?? HostPlatformDetector.Current;
        var envLookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var folderLookup = getSpecialFolder ?? Environment.GetFolderPath;
        var prefix = environmentVariablePrefix.EndsWith('_')
            ? environmentVariablePrefix
            : $"{environmentVariablePrefix}_";

        // 1. Explicit override (highest priority)
        if (!string.IsNullOrWhiteSpace(explicitHomeDirectory))
        {
            var root = explicitHomeDirectory.Trim();
            return CreateConvergedPaths(root, "Explicit", effectivePlatform);
        }

        // 2. <PREFIX>_HOME environment variable override
        var homeEnvName = $"{prefix}HOME";
        var homeEnvValue = envLookup(homeEnvName);
        if (!string.IsNullOrWhiteSpace(homeEnvValue))
        {
            var root = homeEnvValue.Trim();
            return CreateConvergedPaths(root, $"Environment({homeEnvName})", effectivePlatform);
        }

        // 3. Platform-standard directories
        return effectivePlatform switch
        {
            HostPlatform.Windows => ResolveWindowsPaths(appDir, envLookup, folderLookup),
            HostPlatform.MacOS => ResolveMacOsPaths(appDir, envLookup, folderLookup),
            HostPlatform.Linux => ResolveLinuxXdgPaths(appDir, envLookup, folderLookup),
            _ => throw new ArgumentOutOfRangeException(nameof(platform), effectivePlatform, "Unsupported host platform."),
        };
    }

    internal static string CombineForPlatform(HostPlatform platform, params string[] segments)
    {
        if (platform == HostPlatformDetector.Current)
        {
            return Path.Combine(segments);
        }

        var separator = platform == HostPlatform.Windows ? '\\' : '/';
        var result = string.Empty;

        foreach (var raw in segments)
        {
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            if (string.IsNullOrEmpty(result))
            {
                result = raw.TrimEnd('/', '\\');
                if (result.Length == 0 && (raw.StartsWith('/') || raw.StartsWith('\\')))
                {
                    result = separator.ToString();
                }
            }
            else
            {
                var part = raw.Trim('/', '\\');
                if (part.Length > 0)
                {
                    result = result.EndsWith(separator)
                        ? $"{result}{part}"
                        : $"{result}{separator}{part}";
                }
            }
        }

        return result;
    }

    private static ResolvedHostPaths CreateConvergedPaths(
        string homeRoot,
        string source,
        HostPlatform platform)
    {
        var configDir = CombineForPlatform(platform, homeRoot, "config");
        var dataDir = CombineForPlatform(platform, homeRoot, "data");
        var cacheDir = CombineForPlatform(platform, homeRoot, "cache");
        var pluginsDir = CombineForPlatform(platform, dataDir, "plugins");

        return new ResolvedHostPaths(
            homeRoot,
            source,
            configDir,
            source,
            dataDir,
            source,
            cacheDir,
            source,
            pluginsDir,
            source,
            platform);
    }

    private static ResolvedHostPaths ResolveWindowsPaths(
        string appDir,
        Func<string, string?> envLookup,
        Func<Environment.SpecialFolder, string> folderLookup)
    {
        var localAppData = NonEmpty(envLookup("LOCALAPPDATA"))
            ?? NonEmpty(folderLookup(Environment.SpecialFolder.LocalApplicationData));

        if (localAppData is not null)
        {
            var root = CombineForPlatform(HostPlatform.Windows, localAppData, appDir);
            return CreateConvergedPaths(root, "PlatformDefault(LOCALAPPDATA)", HostPlatform.Windows);
        }

        var userProfile = NonEmpty(envLookup("USERPROFILE"))
            ?? NonEmpty(folderLookup(Environment.SpecialFolder.UserProfile))
            ?? ".";

        var fallbackRoot = CombineForPlatform(HostPlatform.Windows, userProfile, $".{appDir}");
        return CreateConvergedPaths(fallbackRoot, "PlatformDefault(USERPROFILE)", HostPlatform.Windows);
    }

    private static ResolvedHostPaths ResolveMacOsPaths(
        string appDir,
        Func<string, string?> envLookup,
        Func<Environment.SpecialFolder, string> folderLookup)
    {
        var userHome = NonEmpty(envLookup("HOME"))
            ?? NonEmpty(folderLookup(Environment.SpecialFolder.UserProfile))
            ?? ".";

        var appSupportRoot = CombineForPlatform(HostPlatform.MacOS, userHome, "Library", "Application Support", appDir);
        var configDir = CombineForPlatform(HostPlatform.MacOS, appSupportRoot, "config");
        var dataDir = CombineForPlatform(HostPlatform.MacOS, appSupportRoot, "data");
        var cacheDir = CombineForPlatform(HostPlatform.MacOS, userHome, "Library", "Caches", appDir);
        var pluginsDir = CombineForPlatform(HostPlatform.MacOS, dataDir, "plugins");

        const string source = "PlatformDefault(macOS)";
        return new ResolvedHostPaths(
            appSupportRoot,
            source,
            configDir,
            source,
            dataDir,
            source,
            cacheDir,
            source,
            pluginsDir,
            source,
            HostPlatform.MacOS);
    }

    private static ResolvedHostPaths ResolveLinuxXdgPaths(
        string appDir,
        Func<string, string?> envLookup,
        Func<Environment.SpecialFolder, string> folderLookup)
    {
        var userHome = NonEmpty(envLookup("HOME"))
            ?? NonEmpty(folderLookup(Environment.SpecialFolder.UserProfile))
            ?? ".";

        var xdgConfig = NonEmpty(envLookup("XDG_CONFIG_HOME"));
        var configDir = xdgConfig is not null
            ? CombineForPlatform(HostPlatform.Linux, xdgConfig, appDir)
            : CombineForPlatform(HostPlatform.Linux, userHome, ".config", appDir);
        var configSource = xdgConfig is not null ? "Environment(XDG_CONFIG_HOME)" : "PlatformDefault(XDG)";

        var xdgData = NonEmpty(envLookup("XDG_DATA_HOME"));
        var dataDir = xdgData is not null
            ? CombineForPlatform(HostPlatform.Linux, xdgData, appDir)
            : CombineForPlatform(HostPlatform.Linux, userHome, ".local", "share", appDir);
        var dataSource = xdgData is not null ? "Environment(XDG_DATA_HOME)" : "PlatformDefault(XDG)";

        var xdgCache = NonEmpty(envLookup("XDG_CACHE_HOME"));
        var cacheDir = xdgCache is not null
            ? CombineForPlatform(HostPlatform.Linux, xdgCache, appDir)
            : CombineForPlatform(HostPlatform.Linux, userHome, ".cache", appDir);
        var cacheSource = xdgCache is not null ? "Environment(XDG_CACHE_HOME)" : "PlatformDefault(XDG)";

        var pluginsDir = CombineForPlatform(HostPlatform.Linux, dataDir, "plugins");

        return new ResolvedHostPaths(
            dataDir,
            dataSource,
            configDir,
            configSource,
            dataDir,
            dataSource,
            cacheDir,
            cacheSource,
            pluginsDir,
            dataSource,
            HostPlatform.Linux);
    }

    private static string? NonEmpty(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
