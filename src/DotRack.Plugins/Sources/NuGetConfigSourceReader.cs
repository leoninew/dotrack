using System.Text.RegularExpressions;
using DotRack.Abstractions.Host;
using Microsoft.Extensions.Configuration;
using NuGet.Configuration;

namespace DotRack.Plugins.Sources;

/// <summary>
/// Opt-in compatibility reader for standard <c>nuget.config</c> files.
/// Disabled by default to prevent ambient machine feeds from hijacking DotRack; enabled only via
/// <c>--nuget-config &lt;path&gt;</c>, <c>&lt;PREFIX&gt;NUGET_CONFIG</c>, or <c>plugins:useNuGetConfig=true</c>.
/// Supports <c>%ENV%</c> expansion and <c>NuGetPackageSourceCredentials_&lt;Name&gt;</c>.
/// </summary>
public sealed partial class NuGetConfigSourceReader
{
    /// <summary>Configuration key enabling standard <c>nuget.config</c> compatibility.</summary>
    public const string UseNuGetConfigKey = "plugins:useNuGetConfig";

    /// <summary>
    /// Determines whether <c>nuget.config</c> compatibility mode is enabled and resolves the explicit path if any.
    /// </summary>
    public static bool IsEnabled(
        IHostMetadata host,
        IConfiguration? configuration,
        string? explicitNuGetConfigPath,
        Func<string, string?>? getEnvironmentVariable,
        out string? resolvedConfigPath)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (!string.IsNullOrWhiteSpace(explicitNuGetConfigPath))
        {
            resolvedConfigPath = Path.GetFullPath(explicitNuGetConfigPath.Trim());
            return true;
        }

        var envLookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var prefix = host.EnvironmentVariablePrefix.EndsWith('_')
            ? host.EnvironmentVariablePrefix
            : $"{host.EnvironmentVariablePrefix}_";

        var envConfigPath = envLookup($"{prefix}NUGET_CONFIG");
        if (!string.IsNullOrWhiteSpace(envConfigPath))
        {
            resolvedConfigPath = Path.GetFullPath(envConfigPath.Trim());
            return true;
        }

        var flag = configuration?[UseNuGetConfigKey];
        if (!string.IsNullOrWhiteSpace(flag) &&
            (string.Equals(flag.Trim(), "true", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(flag.Trim(), "1", StringComparison.Ordinal)))
        {
            resolvedConfigPath = null;
            return true;
        }

        resolvedConfigPath = null;
        return false;
    }

    /// <summary>
    /// Reads sources and credentials from <c>nuget.config</c> when compatibility mode is enabled.
    /// </summary>
    public NuGetConfigLoadResult LoadIfEnabled(
        IHostMetadata host,
        IConfiguration? configuration,
        string? explicitNuGetConfigPath = null,
        Func<string, string?>? getEnvironmentVariable = null,
        string? defaultSettingsRoot = null)
    {
        if (!IsEnabled(host, configuration, explicitNuGetConfigPath, getEnvironmentVariable, out var configPath))
        {
            return NuGetConfigLoadResult.Disabled;
        }

        var envLookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        ISettings settings;

        if (!string.IsNullOrWhiteSpace(configPath))
        {
            if (!File.Exists(configPath))
            {
                throw new SourceOperationException($"Specified nuget.config file '{configPath}' does not exist.");
            }

            var dir = Path.GetDirectoryName(configPath) ?? ".";
            var fileName = Path.GetFileName(configPath);
            settings = Settings.LoadSpecificSettings(dir, fileName);
        }
        else
        {
            settings = Settings.LoadDefaultSettings(defaultSettingsRoot ?? Directory.GetCurrentDirectory());
        }

        var provider = new PackageSourceProvider(settings);
        var packageSources = provider.LoadPackageSources();

        var sources = new List<PluginSourceEntry>();
        var credentials = new Dictionary<string, ResolvedSourceCredential>(StringComparer.OrdinalIgnoreCase);

        foreach (var pkgSource in packageSources)
        {
            var expandedUrl = ExpandPercentEnvVars(pkgSource.Source, envLookup);
            var hasCred = pkgSource.Credentials is not null;

            sources.Add(new PluginSourceEntry
            {
                Name = pkgSource.Name,
                Url = expandedUrl,
                Enabled = pkgSource.IsEnabled,
                ProtocolVersion = pkgSource.ProtocolVersion == 2 ? 2 : 3,
                AuthType = hasCred ? PluginSourceAuthType.Basic : PluginSourceAuthType.None,
                Username = hasCred ? ExpandPercentEnvVars(pkgSource.Credentials!.Username, envLookup) : null,
                IsFromNuGetConfig = true,
            });

            if (pkgSource.Credentials is not null)
            {
                var expandedUser = ExpandPercentEnvVars(pkgSource.Credentials.Username, envLookup);
                var expandedPass = ExpandPercentEnvVars(pkgSource.Credentials.Password, envLookup);

                if (!string.IsNullOrEmpty(expandedPass))
                {
                    credentials[pkgSource.Name] = new ResolvedSourceCredential(
                        expandedUser,
                        expandedPass,
                        PluginSourceAuthType.Basic,
                        ApiKeyHeaderName: null,
                        Provenance: "NuGetConfig");
                }
            }
        }

        // Also check NuGetPackageSourceCredentials_<Name> environment variables for sources from nuget.config.
        foreach (var source in sources)
        {
            if (credentials.ContainsKey(source.Name))
            {
                continue;
            }

            if (TryParseNuGetEnvCredential(source.Name, envLookup, out var envCred) && envCred is not null)
            {
                credentials[source.Name] = envCred;
                source.AuthType = envCred.AuthType;
                source.Username ??= envCred.Username;
            }
        }

        return new NuGetConfigLoadResult(true, sources, credentials);
    }

    /// <summary>
    /// Expands <c>%ENV_VAR%</c> placeholders using <paramref name="envLookup"/>.
    /// </summary>
    public static string ExpandPercentEnvVars(string? value, Func<string, string?> envLookup)
    {
        if (string.IsNullOrEmpty(value) || !value.Contains('%', StringComparison.Ordinal))
        {
            return value ?? string.Empty;
        }

        return PercentEnvRegex().Replace(value, match =>
        {
            var varName = match.Groups[1].Value;
            return envLookup(varName) ?? match.Value;
        });
    }

    /// <summary>
    /// Parses standard NuGet <c>NuGetPackageSourceCredentials_&lt;Name&gt;</c> (<c>Username=...;Password=...</c>).
    /// </summary>
    public static bool TryParseNuGetEnvCredential(
        string sourceName,
        Func<string, string?> envLookup,
        out ResolvedSourceCredential? credential)
    {
        var envKey = $"NuGetPackageSourceCredentials_{sourceName}";
        var raw = envLookup(envKey);
        if (string.IsNullOrWhiteSpace(raw))
        {
            var normalizedKey = $"NuGetPackageSourceCredentials_{PluginSourceStore.NormalizeNameForEnv(sourceName)}";
            if (!string.Equals(normalizedKey, envKey, StringComparison.OrdinalIgnoreCase))
            {
                raw = envLookup(normalizedKey);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    envKey = normalizedKey;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            credential = null;
            return false;
        }

        string? username = null;
        string? password = null;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var k = part[..eq].Trim();
            var v = part[(eq + 1)..].Trim();

            if (string.Equals(k, "Username", StringComparison.OrdinalIgnoreCase))
            {
                username = v;
            }
            else if (string.Equals(k, "Password", StringComparison.OrdinalIgnoreCase))
            {
                password = v;
            }
        }

        if (string.IsNullOrEmpty(password))
        {
            credential = null;
            return false;
        }

        credential = new ResolvedSourceCredential(
            username,
            password,
            PluginSourceAuthType.Basic,
            ApiKeyHeaderName: null,
            Provenance: $"Environment({envKey})");
        return true;
    }

    [GeneratedRegex("%([A-Za-z_][A-Za-z0-9_]*)%", RegexOptions.CultureInvariant)]
    private static partial Regex PercentEnvRegex();
}

/// <summary>
/// Result returned by <see cref="NuGetConfigSourceReader.LoadIfEnabled"/>.
/// </summary>
public sealed record NuGetConfigLoadResult(
    bool IsEnabled,
    IReadOnlyList<PluginSourceEntry> Sources,
    IReadOnlyDictionary<string, ResolvedSourceCredential> Credentials)
{
    /// <summary>Singleton disabled result.</summary>
    public static NuGetConfigLoadResult Disabled { get; } = new(
        false,
        [],
        new Dictionary<string, ResolvedSourceCredential>(StringComparer.OrdinalIgnoreCase));
}
