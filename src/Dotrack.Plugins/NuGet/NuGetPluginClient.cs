using System.Net;
using System.Text;
using Dotrack.Abstractions.Host;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Sources;
using Microsoft.Extensions.Configuration;
using NuGet.Common;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Dotrack.Plugins.NuGet;

/// <summary>
/// Native <c>NuGet.Protocol</c> client for resolving SemVer2 versions and downloading plugin <c>.nupkg</c> archives
/// from public feeds, private authenticated V3/V2 feeds, opt-in <c>nuget.config</c> feeds, and local directory sources.
/// Never spawns external <c>dotnet</c> processes and never leaks plaintext credentials in diagnostics.
/// </summary>
public sealed class NuGetPluginClient
{
    private readonly PluginSourceStore _sourceStore;
    private readonly NuGetConfigSourceReader _nuGetConfigReader;
    private readonly AuthenticatedSourceRepositoryFactory _repositoryFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="NuGetPluginClient"/> class.
    /// </summary>
    public NuGetPluginClient(
        PluginSourceStore? sourceStore = null,
        NuGetConfigSourceReader? nuGetConfigReader = null,
        AuthenticatedSourceRepositoryFactory? repositoryFactory = null)
    {
        _sourceStore = sourceStore ?? new PluginSourceStore();
        _nuGetConfigReader = nuGetConfigReader ?? new NuGetConfigSourceReader();
        _repositoryFactory = repositoryFactory ?? new AuthenticatedSourceRepositoryFactory();
    }

    /// <summary>
    /// Resolves the ordered list of target <see cref="PluginSourceEntry"/> records for a query.
    /// </summary>
    public IReadOnlyList<PluginSourceEntry> ResolveTargetSources(
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        NuGetPluginQueryOptions? options = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);

        var opts = options ?? new NuGetPluginQueryOptions();
        var merged = new List<PluginSourceEntry>(_sourceStore.List(paths));

        var nugetConfig = _nuGetConfigReader.LoadIfEnabled(
            host,
            configuration,
            opts.NuGetConfigPath,
            getEnvironmentVariable);

        if (nugetConfig.IsEnabled)
        {
            var seen = new HashSet<string>(merged.Select(static s => s.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var source in nugetConfig.Sources)
            {
                if (seen.Add(source.Name))
                {
                    merged.Add(source);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(opts.Source))
        {
            var selector = opts.Source.Trim();
            var matched = merged.FirstOrDefault(s =>
                string.Equals(s.Name, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.Url, selector, StringComparison.OrdinalIgnoreCase));

            if (matched is not null)
            {
                return [matched];
            }

            // Support ad-hoc HTTP(S) feed URL or existing local directory path passed to --source.
            if (Uri.TryCreate(selector, UriKind.Absolute, out var uri) &&
                (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                return
                [
                    new PluginSourceEntry
                    {
                        Name = selector,
                        Url = selector,
                        Enabled = true,
                        ProtocolVersion = 3,
                        AuthType = PluginSourceAuthType.None,
                    },
                ];
            }

            var fullLocalPath = Path.GetFullPath(selector);
            if (Directory.Exists(fullLocalPath))
            {
                return
                [
                    new PluginSourceEntry
                    {
                        Name = fullLocalPath,
                        Url = fullLocalPath,
                        Enabled = true,
                        ProtocolVersion = 2,
                        AuthType = PluginSourceAuthType.None,
                    },
                ];
            }

            throw new PluginOperationException(
                $"Plugin source '{selector}' was not found. Add it with 'source add <name> <url>' or pass an existing directory or HTTP(S) feed URL.",
                pluginId: null);
        }

        var enabled = merged.Where(static s => s.Enabled).ToArray();
        if (enabled.Length == 0)
        {
            throw new PluginOperationException(
                "No enabled NuGet plugin sources are configured. Add or enable a source using 'source add' or 'source enable'.",
                pluginId: null);
        }

        return enabled;
    }

    /// <summary>
    /// Queries configured sources via <see cref="FindPackageByIdResource"/> and selects the best matching SemVer2 version.
    /// </summary>
    public async Task<ResolvedNuGetPluginPackage> ResolvePackageAsync(
        string packageId,
        IHostPaths paths,
        IHostMetadata host,
        IConfiguration? configuration,
        TextWriter standardError,
        NuGetPluginQueryOptions? options = null,
        Func<string, string?>? getEnvironmentVariable = null,
        HttpMessageHandler? innerHttpMessageHandler = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(standardError);

        var trimmedId = packageId.Trim();
        var opts = options ?? new NuGetPluginQueryOptions();

        NuGetVersion? requestedVersion = null;
        if (!string.IsNullOrWhiteSpace(opts.Version))
        {
            if (!NuGetVersion.TryParse(opts.Version.Trim(), out requestedVersion))
            {
                throw new PluginOperationException(
                    $"Invalid semantic version '{opts.Version}' specified for plugin '{trimmedId}'.",
                    trimmedId);
            }
        }

        var targetSources = ResolveTargetSources(paths, host, configuration, opts, getEnvironmentVariable);
        var explicitSingleSource = !string.IsNullOrWhiteSpace(opts.Source);

        var resolveOptions = new SourceCredentialResolveOptions
        {
            ExplicitSecret = opts.ExplicitSecret,
            ExplicitSecretProvenance = opts.ExplicitSecretProvenance,
            NuGetConfigPath = opts.NuGetConfigPath,
            Interactive = opts.Interactive,
        };

        using var cacheContext = CreateCacheContext(opts.NoCache);

        ResolvedNuGetPluginPackage? bestMatch = null;
        var sourceErrors = new List<string>();
        var sawAuthError = false;
        var sawPrereleaseOnly = false;

        foreach (var source in targetSources)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // NuGet.Protocol requires ProtocolVersion=2 on local filesystem feeds so FeedTypeUtility
            // auto-detects both flat V2 directories and hierarchical V3 directories instead of invoking HTTP V3 service index.
            var effectiveSource = source.IsLocalDirectory && source.ProtocolVersion != 2
                ? new PluginSourceEntry
                {
                    Name = source.Name,
                    Url = source.Url,
                    Enabled = source.Enabled,
                    ProtocolVersion = 2,
                    AuthType = source.AuthType,
                    Username = source.Username,
                    SecretRef = source.SecretRef,
                    ApiKeyHeaderName = source.ApiKeyHeaderName,
                    AddedAtUtc = source.AddedAtUtc,
                    IsFromNuGetConfig = source.IsFromNuGetConfig,
                }
                : source;

            var authRepo = _repositoryFactory.Create(
                effectiveSource,
                paths,
                host,
                configuration,
                standardError,
                resolveOptions,
                getEnvironmentVariable,
                innerHttpMessageHandler);

            IReadOnlyList<NuGetVersion> allVersions;
            try
            {
                var findResource = await authRepo.Repository
                    .GetResourceAsync<FindPackageByIdResource>(cancellationToken)
                    .ConfigureAwait(false);

                if (findResource is null)
                {
                    throw new PluginOperationException(
                        $"Source '{source.Name}' ({source.Url}) does not support NuGet package lookup.",
                        trimmedId);
                }

                var versions = await findResource
                    .GetAllVersionsAsync(trimmedId, cacheContext, NullLogger.Instance, cancellationToken)
                    .ConfigureAwait(false);

                allVersions = versions?.ToArray() ?? [];
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not PluginOperationException)
            {
                var formatted = FormatProtocolError(
                    ex,
                    source,
                    host,
                    authRepo.Credential,
                    opts.ExplicitSecret,
                    out var isAuthError);

                if (explicitSingleSource)
                {
                    throw new PluginOperationException(formatted, trimmedId, ex);
                }

                sawAuthError |= isAuthError;
                sourceErrors.Add(formatted);
                continue;
            }

            if (allVersions.Count == 0)
            {
                continue;
            }

            NuGetVersion? selected = null;
            if (requestedVersion is not null)
            {
                selected = allVersions.FirstOrDefault(v =>
                    v.Equals(requestedVersion, VersionComparison.VersionRelease));
            }
            else
            {
                var eligible = opts.IncludePrerelease
                    ? allVersions
                    : allVersions.Where(static v => !v.IsPrerelease).ToArray();

                if (eligible.Count == 0 && allVersions.Any(static v => v.IsPrerelease))
                {
                    sawPrereleaseOnly = true;
                }
                else if (eligible.Count > 0)
                {
                    selected = eligible.OrderByDescending(static v => v, VersionComparer.Default).First();
                }
            }

            if (selected is null)
            {
                continue;
            }

            if (requestedVersion is not null)
            {
                return new ResolvedNuGetPluginPackage(trimmedId, selected, source, authRepo);
            }

            if (bestMatch is null || VersionComparer.Default.Compare(selected, bestMatch.Version) > 0)
            {
                bestMatch = new ResolvedNuGetPluginPackage(trimmedId, selected, source, authRepo);
            }
        }

        if (bestMatch is not null)
        {
            return bestMatch;
        }

        if (sawAuthError || sourceErrors.Count > 0)
        {
            throw new PluginOperationException(
                $"Failed to resolve plugin '{trimmedId}' from configured sources:\n  - {string.Join("\n  - ", sourceErrors)}",
                trimmedId);
        }

        if (requestedVersion is not null)
        {
            throw new PluginOperationException(
                $"Plugin '{trimmedId}' version '{requestedVersion.ToNormalizedString()}' was not found in the configured sources. Try '--no-cache' if the package was just published.",
                trimmedId);
        }

        if (sawPrereleaseOnly && !opts.IncludePrerelease)
        {
            throw new PluginOperationException(
                $"Plugin '{trimmedId}' only has prerelease versions available. Re-run with '--prerelease' to install a prerelease version.",
                trimmedId);
        }

        throw new PluginOperationException(
            $"Plugin '{trimmedId}' was not found in the configured NuGet sources.",
            trimmedId);
    }

    /// <summary>
    /// Downloads a resolved <c>.nupkg</c> package to <c>&lt;CacheDir&gt;/downloads/</c> via <see cref="FindPackageByIdResource"/>.
    /// </summary>
    public async Task<DownloadedNuGetPluginPackage> DownloadPackageAsync(
        ResolvedNuGetPluginPackage resolved,
        IHostPaths paths,
        IHostMetadata host,
        NuGetPluginQueryOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(host);

        var opts = options ?? new NuGetPluginQueryOptions();
        var downloadsDir = Path.Combine(paths.CacheDirectory, "downloads");
        Directory.CreateDirectory(downloadsDir);

        var safeId = PluginDirectoryLayout.ValidatePathSegment(resolved.PackageId, "packageId");
        var safeVersion = PluginDirectoryLayout.ValidatePathSegment(resolved.Version.ToNormalizedString(), "version");
        var fileName = $"{safeId}.{safeVersion}.{Guid.NewGuid():N}.nupkg";
        var downloadPath = Path.Combine(downloadsDir, fileName);

        using var cacheContext = CreateCacheContext(opts.NoCache);

        try
        {
            var findResource = await resolved.AuthenticatedRepository.Repository
                .GetResourceAsync<FindPackageByIdResource>(cancellationToken)
                .ConfigureAwait(false)
                ?? throw new PluginOperationException(
                    $"Source '{resolved.Source.Name}' ({resolved.Source.Url}) does not support NuGet package downloads.",
                    resolved.PackageId);

            bool copied;
            await using (var fileStream = new FileStream(downloadPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                copied = await findResource
                    .CopyNupkgToStreamAsync(
                        resolved.PackageId,
                        resolved.Version,
                        fileStream,
                        cacheContext,
                        NullLogger.Instance,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!copied || !File.Exists(downloadPath) || new FileInfo(downloadPath).Length == 0)
            {
                TryDeleteFileQuietly(downloadPath);
                throw new PluginOperationException(
                    $"Failed to download '{resolved.PackageId} {resolved.Version.ToNormalizedString()}' from source '{resolved.Source.Name}'.",
                    resolved.PackageId);
            }

            return new DownloadedNuGetPluginPackage(
                resolved.PackageId,
                resolved.Version,
                resolved.Source.Name,
                resolved.Source.Url,
                downloadPath);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFileQuietly(downloadPath);
            throw;
        }
        catch (Exception ex) when (ex is not PluginOperationException)
        {
            TryDeleteFileQuietly(downloadPath);
            var formatted = FormatProtocolError(
                ex,
                resolved.Source,
                host,
                resolved.AuthenticatedRepository.Credential,
                opts.ExplicitSecret,
                out _);
            throw new PluginOperationException(formatted, resolved.PackageId, ex);
        }
    }

    internal static string SanitizeSecrets(
        string message,
        ResolvedSourceCredential? credential,
        string? explicitSecret)
    {
        if (string.IsNullOrEmpty(message))
        {
            return message;
        }

        var result = message;
        var secrets = new List<string>();

        if (!string.IsNullOrEmpty(credential?.Secret))
        {
            secrets.Add(credential.Secret);
            if (credential.AuthType == PluginSourceAuthType.Basic)
            {
                var basicPayload = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes($"{credential.Username ?? string.Empty}:{credential.Secret}"));
                secrets.Add(basicPayload);
            }
        }

        if (!string.IsNullOrEmpty(explicitSecret))
        {
            secrets.Add(explicitSecret);
        }

        foreach (var secret in secrets.Where(static s => s.Length >= 3))
        {
            result = result.Replace(secret, "***", StringComparison.Ordinal);
        }

        return result;
    }

    private static SourceCacheContext CreateCacheContext(bool noCache)
    {
        return new SourceCacheContext
        {
            NoCache = noCache,
            DirectDownload = noCache,
            RefreshMemoryCache = noCache,
        };
    }

    private static string FormatProtocolError(
        Exception exception,
        PluginSourceEntry source,
        IHostMetadata host,
        ResolvedSourceCredential? credential,
        string? explicitSecret,
        out bool isAuthError)
    {
        var statusCode = TryExtractHttpStatusCode(exception);
        var normalized = PluginSourceStore.NormalizeNameForEnv(source.Name);
        var prefix = host.EnvironmentVariablePrefix.EndsWith('_')
            ? host.EnvironmentVariablePrefix
            : $"{host.EnvironmentVariablePrefix}_";

        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            isAuthError = true;
            var codeNumber = (int)statusCode;
            var reason = statusCode == HttpStatusCode.Unauthorized ? "Unauthorized" : "Forbidden";
            return $"Authentication failed for source '{source.Name}' ({source.Url}) with HTTP {codeNumber} {reason}. " +
                   $"Provide valid credentials via '--password-stdin', '--password-env <VAR>', " +
                   $"'{prefix}SOURCE_{normalized}_PASSWORD' / '_TOKEN' / '_API_KEY', or 'source add --secret-ref env:<VAR>'.";
        }

        isAuthError = false;
        var detail = BuildSanitizedExceptionSummary(exception, credential, explicitSecret);
        return $"Failed to access source '{source.Name}' ({source.Url}): {detail}";
    }

    private static HttpStatusCode? TryExtractHttpStatusCode(Exception exception)
    {
        var allExceptions = FlattenExceptions(exception).ToArray();

        // First pass: trust explicit HttpRequestException.StatusCode before any string heuristics
        // (avoids false positives such as port numbers like ":54032" matching "403").
        foreach (var ex in allExceptions)
        {
            if (ex is HttpRequestException httpEx && httpEx.StatusCode.HasValue)
            {
                return httpEx.StatusCode.Value;
            }
        }

        // Second pass: fallback for protocol wrappers that only embed HTTP reason phrases.
        foreach (var ex in allExceptions)
        {
            var msg = ex.Message;
            if (string.IsNullOrEmpty(msg))
            {
                continue;
            }

            if (msg.Contains("401 (Unauthorized)", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase))
            {
                return HttpStatusCode.Unauthorized;
            }

            if (msg.Contains("403 (Forbidden)", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Forbidden", StringComparison.OrdinalIgnoreCase))
            {
                return HttpStatusCode.Forbidden;
            }
        }

        return null;
    }

    private static string BuildSanitizedExceptionSummary(
        Exception exception,
        ResolvedSourceCredential? credential,
        string? explicitSecret)
    {
        var messages = FlattenExceptions(exception)
            .Select(static e => e.Message)
            .Where(static m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var joined = messages.Length == 0 ? exception.GetType().Name : string.Join(" -> ", messages);
        return SanitizeSecrets(joined, credential, explicitSecret);
    }

    private static IEnumerable<Exception> FlattenExceptions(Exception root)
    {
        var stack = new Stack<Exception>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;

            if (current is AggregateException agg)
            {
                foreach (var inner in agg.InnerExceptions)
                {
                    stack.Push(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                stack.Push(current.InnerException);
            }
        }
    }

    private static void TryDeleteFileQuietly(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }
}
