using Dotrack.Abstractions.Host;
using Microsoft.Extensions.Configuration;

namespace Dotrack.Plugins.Sources;

/// <summary>
/// Options controlling per-invocation credential resolution across the 5-level priority chain.
/// </summary>
public sealed class SourceCredentialResolveOptions
{
    /// <summary>Gets or sets a secret supplied directly via <c>--password-stdin</c> or <c>--password-env</c>.</summary>
    public string? ExplicitSecret { get; init; }

    /// <summary>Gets or sets a non-secret label describing the explicit input (for example, <c>"CommandLine(--password-stdin)"</c>).</summary>
    public string? ExplicitSecretProvenance { get; init; }

    /// <summary>Gets or sets an explicit username override.</summary>
    public string? ExplicitUsername { get; init; }

    /// <summary>Gets or sets an explicit auth type override.</summary>
    public PluginSourceAuthType? ExplicitAuthType { get; init; }

    /// <summary>Gets or sets an explicit custom API Key header override.</summary>
    public string? ExplicitApiKeyHeaderName { get; init; }

    /// <summary>Gets or sets an explicit <c>--nuget-config</c> file path.</summary>
    public string? NuGetConfigPath { get; init; }

    /// <summary>Gets or sets a value indicating whether interactive credential prompts are allowed (default: <see langword="false"/>).</summary>
    public bool Interactive { get; init; }
}

/// <summary>
/// Resolves credentials for a <see cref="PluginSourceEntry"/> strictly following the 5-level priority order:
/// 1) Command-level <c>--password-stdin</c> / <c>--password-env</c>;
/// 2) Convention environment variables (<c>&lt;PREFIX&gt;SOURCE_&lt;NORMALIZED_NAME&gt;_*</c> and <c>NuGetPackageSourceCredentials_&lt;Name&gt;</c>);
/// 3) <c>sources.json</c> <c>secretRef: env:&lt;VAR&gt;</c>;
/// 4) Machine-local <see cref="ICredentialStore"/> (Windows DPAPI / OS Keyring / POSIX 0600 <c>credentials.json</c>);
/// 5) Opt-in <c>nuget.config</c> fallback.
/// </summary>
public sealed class SourceCredentialResolver
{
    private readonly ICredentialStore _credentialStore;
    private readonly NuGetConfigSourceReader _nuGetConfigReader;

    /// <summary>
    /// Initializes a new instance of the <see cref="SourceCredentialResolver"/> class.
    /// </summary>
    public SourceCredentialResolver(
        ICredentialStore? credentialStore = null,
        NuGetConfigSourceReader? nuGetConfigReader = null)
    {
        _credentialStore = credentialStore ?? new CrossPlatformCredentialStore();
        _nuGetConfigReader = nuGetConfigReader ?? new NuGetConfigSourceReader();
    }

    /// <summary>
    /// Resolves the highest-priority credential for <paramref name="source"/>, or returns <see langword="null"/> for anonymous access.
    /// </summary>
    public ResolvedSourceCredential? Resolve(
        PluginSourceEntry source,
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        TextWriter standardError,
        SourceCredentialResolveOptions? options = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(standardError);

        var opts = options ?? new SourceCredentialResolveOptions();
        var envLookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var prefix = host.EnvironmentVariablePrefix.EndsWith('_')
            ? host.EnvironmentVariablePrefix
            : $"{host.EnvironmentVariablePrefix}_";

        // Level 1: Command-level secure input (--password-stdin / --password-env)
        if (!string.IsNullOrEmpty(opts.ExplicitSecret))
        {
            var authType = ResolveEffectiveAuthType(opts.ExplicitAuthType, source.AuthType, PluginSourceAuthType.Basic);
            var headerName = ResolveApiKeyHeader(authType, opts.ExplicitApiKeyHeaderName, source.ApiKeyHeaderName);
            return new ResolvedSourceCredential(
                opts.ExplicitUsername ?? source.Username,
                opts.ExplicitSecret,
                authType,
                headerName,
                opts.ExplicitSecretProvenance ?? "CommandLine");
        }

        // Level 2: Dotrack convention environment variables (<PREFIX>SOURCE_<NORMALIZED_NAME>_*) & NuGetPackageSourceCredentials_<Name>
        var normalized = PluginSourceStore.NormalizeNameForEnv(source.Name);
        var envPrefix = $"{prefix}SOURCE_{normalized}_";
        var envUser = NonEmpty(envLookup($"{envPrefix}USERNAME")) ?? opts.ExplicitUsername ?? source.Username;
        var envHeader = NonEmpty(envLookup($"{envPrefix}API_KEY_HEADER")) ?? opts.ExplicitApiKeyHeaderName ?? source.ApiKeyHeaderName;

        var envToken = NonEmpty(envLookup($"{envPrefix}TOKEN"));
        if (envToken is not null)
        {
            return new ResolvedSourceCredential(
                envUser,
                envToken,
                opts.ExplicitAuthType ?? PluginSourceAuthType.Bearer,
                ApiKeyHeaderName: null,
                Provenance: $"Environment({envPrefix}TOKEN)");
        }

        var envApiKey = NonEmpty(envLookup($"{envPrefix}API_KEY"));
        if (envApiKey is not null)
        {
            var authType = opts.ExplicitAuthType ?? PluginSourceAuthType.ApiKey;
            return new ResolvedSourceCredential(
                envUser,
                envApiKey,
                authType,
                ResolveApiKeyHeader(authType, envHeader, null),
                Provenance: $"Environment({envPrefix}API_KEY)");
        }

        var envPassword = NonEmpty(envLookup($"{envPrefix}PASSWORD"));
        if (envPassword is not null)
        {
            var authType = ResolveEffectiveAuthType(opts.ExplicitAuthType, source.AuthType, PluginSourceAuthType.Basic);
            return new ResolvedSourceCredential(
                envUser,
                envPassword,
                authType,
                ResolveApiKeyHeader(authType, envHeader, null),
                Provenance: $"Environment({envPrefix}PASSWORD)");
        }

        if (NuGetConfigSourceReader.TryParseNuGetEnvCredential(source.Name, envLookup, out var nugetEnvCred) &&
            nugetEnvCred is not null)
        {
            return nugetEnvCred with
            {
                Username = nugetEnvCred.Username ?? envUser,
            };
        }

        // Level 3: sources.json secretRef ("env:<VAR>")
        if (!string.IsNullOrWhiteSpace(source.SecretRef) &&
            source.SecretRef.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
        {
            var refVarName = source.SecretRef[4..].Trim();
            var refValue = NonEmpty(envLookup(refVarName));
            if (refValue is not null)
            {
                var authType = ResolveEffectiveAuthType(opts.ExplicitAuthType, source.AuthType, PluginSourceAuthType.Basic);
                return new ResolvedSourceCredential(
                    opts.ExplicitUsername ?? source.Username,
                    refValue,
                    authType,
                    ResolveApiKeyHeader(authType, opts.ExplicitApiKeyHeaderName, source.ApiKeyHeaderName),
                    Provenance: $"SecretRef(env:{refVarName})");
            }
        }

        // Level 4: Machine-local ICredentialStore (DPAPI / Keyring / POSIX 0600 credentials.json)
        var storeKey = !string.IsNullOrWhiteSpace(source.SecretRef) &&
                       source.SecretRef.StartsWith("store:", StringComparison.OrdinalIgnoreCase)
            ? source.SecretRef[6..].Trim()
            : source.Name;

        var stored = _credentialStore.TryLoad(paths, storeKey, standardError);
        if (stored is not null && !string.IsNullOrEmpty(stored.Secret))
        {
            var authType = ResolveEffectiveAuthType(opts.ExplicitAuthType, stored.AuthType, source.AuthType);
            return new ResolvedSourceCredential(
                opts.ExplicitUsername ?? stored.Username ?? source.Username,
                stored.Secret,
                authType,
                ResolveApiKeyHeader(authType, opts.ExplicitApiKeyHeaderName, stored.ApiKeyHeaderName ?? source.ApiKeyHeaderName),
                Provenance: "CredentialStore");
        }

        // Level 5: Opt-in nuget.config fallback
        var nugetConfigResult = _nuGetConfigReader.LoadIfEnabled(
            host,
            configuration,
            opts.NuGetConfigPath,
            envLookup);

        if (nugetConfigResult.IsEnabled &&
            nugetConfigResult.Credentials.TryGetValue(source.Name, out var nugetConfigCred))
        {
            return nugetConfigCred;
        }

        return null;
    }

    private static PluginSourceAuthType ResolveEffectiveAuthType(
        PluginSourceAuthType? preferred,
        PluginSourceAuthType configured,
        PluginSourceAuthType fallback)
    {
        if (preferred.HasValue && preferred.Value != PluginSourceAuthType.None)
        {
            return preferred.Value;
        }

        if (configured != PluginSourceAuthType.None)
        {
            return configured;
        }

        return fallback == PluginSourceAuthType.None ? PluginSourceAuthType.Basic : fallback;
    }

    private static string? ResolveApiKeyHeader(
        PluginSourceAuthType authType,
        string? primary,
        string? secondary)
    {
        if (authType != PluginSourceAuthType.ApiKey)
        {
            return null;
        }

        return NonEmpty(primary) ?? NonEmpty(secondary) ?? PluginSourceEntry.DefaultApiKeyHeaderName;
    }

    private static string? NonEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
