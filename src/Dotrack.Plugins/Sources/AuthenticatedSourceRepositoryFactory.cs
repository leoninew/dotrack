using System.Net;
using Dotrack.Abstractions.Host;
using Microsoft.Extensions.Configuration;
using NuGet.Configuration;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;

namespace Dotrack.Plugins.Sources;

/// <summary>
/// Builds authenticated <see cref="SourceRepository"/> instances for <c>NuGet.Protocol</c> operations (consumed by <c>T09</c>/<c>T10</c>),
/// supporting Basic/PAT (<see cref="PackageSourceCredential"/>), API Key and Bearer Token (<see cref="SourceAuthDelegatingHandler"/>),
/// non-interactive default <see cref="ICredentialService"/> protection, and injectable inner <see cref="HttpMessageHandler"/> for unit tests.
/// </summary>
public sealed class AuthenticatedSourceRepositoryFactory
{
    private readonly SourceCredentialResolver _credentialResolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuthenticatedSourceRepositoryFactory"/> class.
    /// </summary>
    public AuthenticatedSourceRepositoryFactory(SourceCredentialResolver? credentialResolver = null)
    {
        _credentialResolver = credentialResolver ?? new SourceCredentialResolver();
    }

    /// <summary>
    /// Builds a NuGet <see cref="PackageSource"/> and authenticated <see cref="SourceRepository"/> for <paramref name="source"/>.
    /// </summary>
    /// <param name="source">Target configured source entry.</param>
    /// <param name="paths">Host paths used for credential store and config lookup.</param>
    /// <param name="host">Host metadata (including environment variable prefix).</param>
    /// <param name="configuration">Optional layered host configuration.</param>
    /// <param name="standardError">Diagnostic error writer (for permission warnings).</param>
    /// <param name="resolveOptions">Optional command-line credential &amp; interactive flags.</param>
    /// <param name="getEnvironmentVariable">Optional injectable environment lookup.</param>
    /// <param name="innerHttpMessageHandler">Optional inner HTTP handler for tests.</param>
    /// <param name="credentialServiceFactory">
    /// Optional factory producing a NuGet <see cref="ICredentialService"/> given the effective <c>nonInteractive</c> flag
    /// (defaults to <c>true</c> unless <see cref="SourceCredentialResolveOptions.Interactive"/> is enabled).
    /// </param>
    public AuthenticatedSourceRepository Create(
        PluginSourceEntry source,
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        TextWriter standardError,
        SourceCredentialResolveOptions? resolveOptions = null,
        Func<string, string?>? getEnvironmentVariable = null,
        HttpMessageHandler? innerHttpMessageHandler = null,
        Func<bool, ICredentialService>? credentialServiceFactory = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(standardError);

        var opts = resolveOptions ?? new SourceCredentialResolveOptions();
        var nonInteractive = !opts.Interactive;
        var resolvedCredential = _credentialResolver.Resolve(
            source,
            paths,
            host,
            configuration,
            standardError,
            opts,
            getEnvironmentVariable);

        var packageSource = new PackageSource(source.Url, source.Name, source.Enabled)
        {
            ProtocolVersion = source.ProtocolVersion == 2 ? 2 : 3,
        };

        // Attach standard NuGet PackageSourceCredential for Basic / PAT sources.
        if (resolvedCredential is { AuthType: PluginSourceAuthType.Basic })
        {
            packageSource.Credentials = new PackageSourceCredential(
                source.Name,
                resolvedCredential.Username ?? string.Empty,
                resolvedCredential.Secret,
                isPasswordClearText: true,
                validAuthenticationTypesText: "basic");
        }

        // Configure optional NuGet CredentialService with non-interactive protection by default.
        if (credentialServiceFactory is not null)
        {
            HttpHandlerResourceV3.CredentialService = new Lazy<ICredentialService>(() =>
                credentialServiceFactory(nonInteractive));
        }

        var providers = new List<Lazy<INuGetResourceProvider>>();
        if (!source.IsLocalDirectory && (resolvedCredential is not null || innerHttpMessageHandler is not null))
        {
            providers.Add(new Lazy<INuGetResourceProvider>(() =>
                new AuthenticatedHttpHandlerResourceProvider(resolvedCredential, innerHttpMessageHandler)));
        }

        providers.AddRange(Repository.Provider.GetCoreV3());

        var repository = new SourceRepository(packageSource, providers);
        return new AuthenticatedSourceRepository(source, packageSource, repository, resolvedCredential, nonInteractive);
    }

    private sealed class AuthenticatedHttpHandlerResourceProvider(
        ResolvedSourceCredential? credential,
        HttpMessageHandler? innerHandler) : ResourceProvider(
            typeof(HttpHandlerResource),
            nameof(AuthenticatedHttpHandlerResourceProvider),
            before: nameof(HttpHandlerResourceV3Provider))
    {
        public override Task<Tuple<bool, INuGetResource?>> TryCreate(SourceRepository source, CancellationToken token)
        {
            if (!source.PackageSource.IsHttp)
            {
                return Task.FromResult(new Tuple<bool, INuGetResource?>(false, null));
            }

            HttpMessageHandler clientHandler = innerHandler ?? new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            };
            HttpMessageHandler messageHandler = credential is not null
                ? new SourceAuthDelegatingHandler(credential, clientHandler)
                : clientHandler;

            var resource = new HttpHandlerResourceV3(
                clientHandler as HttpClientHandler ?? new HttpClientHandler(),
                messageHandler);

            return Task.FromResult<Tuple<bool, INuGetResource?>>(new Tuple<bool, INuGetResource?>(true, resource));
        }
    }
}

/// <summary>
/// Container pairing a Dotrack <see cref="PluginSourceEntry"/> with its authenticated <see cref="SourceRepository"/>.
/// </summary>
public sealed record AuthenticatedSourceRepository(
    PluginSourceEntry Source,
    PackageSource PackageSource,
    SourceRepository Repository,
    ResolvedSourceCredential? Credential,
    bool NonInteractive);
