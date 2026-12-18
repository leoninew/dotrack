using Dotrack.Core.Configuration;
using Xunit;

namespace Dotrack.Core.Tests.Configuration;

public sealed class HostPathsResolverTests
{
    [Fact]
    public void Resolve_ExplicitHomeDirectory_ConvergesAllDirectoriesWithExplicitSource()
    {
        var paths = HostPathsResolver.Resolve(
            applicationDirectoryName: "dotrack",
            environmentVariablePrefix: "DOTRACK_",
            getEnvironmentVariable: static _ => "/ignored/env/home",
            platform: HostPlatform.Linux,
            explicitHomeDirectory: "/custom/explicit/home");

        Assert.Equal("/custom/explicit/home", paths.HomeDirectory);
        Assert.Equal("/custom/explicit/home/config", paths.ConfigDirectory);
        Assert.Equal("/custom/explicit/home/data", paths.DataDirectory);
        Assert.Equal("/custom/explicit/home/data/plugins", paths.PluginsDirectory);
        Assert.Equal("/custom/explicit/home/cache", paths.CacheDirectory);
        Assert.Equal("Explicit", paths.HomeSource);
        Assert.Equal("Explicit", paths.ConfigSource);
        Assert.Equal("Explicit", paths.DataSource);
        Assert.Equal("Explicit", paths.PluginsSource);
        Assert.Equal("Explicit", paths.CacheSource);
    }

    [Fact]
    public void Resolve_EnvHomeOverride_ConvergesUnderPrefixHomeForDefaultAndWhiteLabel()
    {
        var env = new Dictionary<string, string?>
        {
            ["ACME_HOME"] = "/srv/acme-home",
        };

        var paths = HostPathsResolver.Resolve(
            applicationDirectoryName: "acme",
            environmentVariablePrefix: "ACME_",
            getEnvironmentVariable: key => env.TryGetValue(key, out var val) ? val : null,
            platform: HostPlatform.Linux);

        Assert.Equal("/srv/acme-home", paths.HomeDirectory);
        Assert.Equal("/srv/acme-home/config", paths.ConfigDirectory);
        Assert.Equal("/srv/acme-home/data", paths.DataDirectory);
        Assert.Equal("/srv/acme-home/data/plugins", paths.PluginsDirectory);
        Assert.Equal("/srv/acme-home/cache", paths.CacheDirectory);
        Assert.Equal("Environment(ACME_HOME)", paths.HomeSource);
        Assert.Equal("Environment(ACME_HOME)", paths.ConfigSource);
    }

    [Fact]
    public void Resolve_Windows_UsesLocalAppDataAndFallsBackToUserProfile()
    {
        var withLocalAppData = new Dictionary<string, string?>
        {
            ["LOCALAPPDATA"] = @"C:\Users\alice\AppData\Local",
            ["USERPROFILE"] = @"C:\Users\alice",
        };

        var paths = HostPathsResolver.Resolve(
            applicationDirectoryName: "dotrack",
            getEnvironmentVariable: key => withLocalAppData.TryGetValue(key, out var val) ? val : null,
            platform: HostPlatform.Windows,
            getSpecialFolder: static _ => string.Empty);

        Assert.Equal(@"C:\Users\alice\AppData\Local\dotrack", paths.HomeDirectory);
        Assert.Equal(@"C:\Users\alice\AppData\Local\dotrack\config", paths.ConfigDirectory);
        Assert.Equal(@"C:\Users\alice\AppData\Local\dotrack\data", paths.DataDirectory);
        Assert.Equal(@"C:\Users\alice\AppData\Local\dotrack\data\plugins", paths.PluginsDirectory);
        Assert.Equal(@"C:\Users\alice\AppData\Local\dotrack\cache", paths.CacheDirectory);
        Assert.Equal("PlatformDefault(LOCALAPPDATA)", paths.ConfigSource);

        var withoutLocalAppData = new Dictionary<string, string?>
        {
            ["USERPROFILE"] = @"C:\Users\alice",
        };

        var fallbackPaths = HostPathsResolver.Resolve(
            applicationDirectoryName: "dotrack",
            getEnvironmentVariable: key => withoutLocalAppData.TryGetValue(key, out var val) ? val : null,
            platform: HostPlatform.Windows,
            getSpecialFolder: static _ => string.Empty);

        Assert.Equal(@"C:\Users\alice\.dotrack", fallbackPaths.HomeDirectory);
        Assert.Equal(@"C:\Users\alice\.dotrack\config", fallbackPaths.ConfigDirectory);
        Assert.Equal("PlatformDefault(USERPROFILE)", fallbackPaths.ConfigSource);
    }

    [Fact]
    public void Resolve_MacOS_UsesApplicationSupportAndCaches()
    {
        var env = new Dictionary<string, string?>
        {
            ["HOME"] = "/Users/alice",
        };

        var paths = HostPathsResolver.Resolve(
            applicationDirectoryName: "dotrack",
            getEnvironmentVariable: key => env.TryGetValue(key, out var val) ? val : null,
            platform: HostPlatform.MacOS,
            getSpecialFolder: static _ => string.Empty);

        Assert.Equal("/Users/alice/Library/Application Support/dotrack", paths.HomeDirectory);
        Assert.Equal("/Users/alice/Library/Application Support/dotrack/config", paths.ConfigDirectory);
        Assert.Equal("/Users/alice/Library/Application Support/dotrack/data", paths.DataDirectory);
        Assert.Equal("/Users/alice/Library/Application Support/dotrack/data/plugins", paths.PluginsDirectory);
        Assert.Equal("/Users/alice/Library/Caches/dotrack", paths.CacheDirectory);
        Assert.Equal("PlatformDefault(macOS)", paths.CacheSource);
    }

    [Fact]
    public void Resolve_Linux_FollowsXdgBaseDirectorySpecAndOverrides()
    {
        var defaultEnv = new Dictionary<string, string?>
        {
            ["HOME"] = "/home/alice",
        };

        var defaultPaths = HostPathsResolver.Resolve(
            applicationDirectoryName: "dotrack",
            getEnvironmentVariable: key => defaultEnv.TryGetValue(key, out var val) ? val : null,
            platform: HostPlatform.Linux,
            getSpecialFolder: static _ => string.Empty);

        Assert.Equal("/home/alice/.config/dotrack", defaultPaths.ConfigDirectory);
        Assert.Equal("/home/alice/.local/share/dotrack", defaultPaths.DataDirectory);
        Assert.Equal("/home/alice/.local/share/dotrack/plugins", defaultPaths.PluginsDirectory);
        Assert.Equal("/home/alice/.cache/dotrack", defaultPaths.CacheDirectory);
        Assert.Equal("PlatformDefault(XDG)", defaultPaths.ConfigSource);

        var xdgEnv = new Dictionary<string, string?>
        {
            ["HOME"] = "/home/alice",
            ["XDG_CONFIG_HOME"] = "/xdg/cfg",
            ["XDG_DATA_HOME"] = "/xdg/data",
            ["XDG_CACHE_HOME"] = "/xdg/cache",
        };

        var xdgPaths = HostPathsResolver.Resolve(
            applicationDirectoryName: "mycli",
            getEnvironmentVariable: key => xdgEnv.TryGetValue(key, out var val) ? val : null,
            platform: HostPlatform.Linux,
            getSpecialFolder: static _ => string.Empty);

        Assert.Equal("/xdg/cfg/mycli", xdgPaths.ConfigDirectory);
        Assert.Equal("/xdg/data/mycli", xdgPaths.DataDirectory);
        Assert.Equal("/xdg/data/mycli/plugins", xdgPaths.PluginsDirectory);
        Assert.Equal("/xdg/cache/mycli", xdgPaths.CacheDirectory);
        Assert.Equal("Environment(XDG_CONFIG_HOME)", xdgPaths.ConfigSource);
        Assert.Equal("Environment(XDG_DATA_HOME)", xdgPaths.DataSource);
        Assert.Equal("Environment(XDG_CACHE_HOME)", xdgPaths.CacheSource);
    }
}
