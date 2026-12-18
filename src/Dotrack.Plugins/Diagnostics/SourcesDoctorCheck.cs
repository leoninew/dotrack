using System.Net;
using Dotrack.Plugins.NuGet;
using Dotrack.Plugins.Sources;
using NuGet.Protocol.Core.Types;

namespace Dotrack.Plugins.Diagnostics;

/// <summary>
/// Validates <c>&lt;ConfigDir&gt;/sources.json</c>, local directory source readability, and HTTP(S) NuGet source
/// connectivity and authentication using strict short timeouts and zero credential leakage.
/// </summary>
public sealed class SourcesDoctorCheck(
    PluginSourceStore? sourceStore = null,
    NuGetConfigSourceReader? nuGetConfigReader = null,
    AuthenticatedSourceRepositoryFactory? repositoryFactory = null) : IDoctorCheck
{
    private readonly PluginSourceStore _sourceStore = sourceStore ?? new PluginSourceStore();
    private readonly NuGetConfigSourceReader _nuGetConfigReader = nuGetConfigReader ?? new NuGetConfigSourceReader();
    private readonly AuthenticatedSourceRepositoryFactory _repositoryFactory = repositoryFactory ?? new AuthenticatedSourceRepositoryFactory();

    /// <inheritdoc />
    public string Category => "sources";

    /// <inheritdoc />
    public async Task<IReadOnlyList<DoctorCheckResult>> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<DoctorCheckResult>();
        var sourcesPath = PluginSourceStore.GetFilePath(context.Paths);
        var sources = new List<PluginSourceEntry>();

        // 1. Validate sources.json strictly read-only (do not create file on disk during doctor).
        if (!File.Exists(sourcesPath))
        {
            results.Add(new DoctorCheckResult(
                Category,
                "sources.file",
                DoctorCheckStatus.Pass,
                $"Sources file '{sourcesPath}' not initialized yet (default public '{PluginSourceStore.DefaultNuGetOrgName}' applies).",
                Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = sourcesPath }));

            sources.Add(new PluginSourceEntry
            {
                Name = PluginSourceStore.DefaultNuGetOrgName,
                Url = PluginSourceStore.DefaultNuGetOrgUrl,
                Enabled = true,
                ProtocolVersion = 3,
                AuthType = PluginSourceAuthType.None,
            });
        }
        else
        {
            try
            {
                var doc = _sourceStore.Load(context.Paths);
                var secretRefViolation = false;
                foreach (var entry in doc.Sources)
                {
                    if (!string.IsNullOrWhiteSpace(entry.SecretRef))
                    {
                        try
                        {
                            _ = PluginSourceStore.ValidateSecretRef(entry.SecretRef);
                        }
                        catch (SourceOperationException)
                        {
                            secretRefViolation = true;
                            results.Add(new DoctorCheckResult(
                                Category,
                                $"source.{entry.Name}.secretRef",
                                DoctorCheckStatus.Fail,
                                $"Source '{entry.Name}' in '{sourcesPath}' has an unsafe secretRef (plaintext secrets are forbidden).",
                                Remediation: $"Replace secretRef with 'env:<VAR>' or remove and re-add '{entry.Name}' using '--secret-ref' or '--password-stdin'.",
                                Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["source"] = entry.Name }));
                        }
                    }
                }

                if (!secretRefViolation)
                {
                    results.Add(new DoctorCheckResult(
                        Category,
                        "sources.file",
                        DoctorCheckStatus.Pass,
                        $"Sources file '{sourcesPath}' is valid ({doc.Sources.Count} configured source(s)).",
                        Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = sourcesPath }));
                }

                sources.AddRange(doc.Sources);
            }
            catch (Exception ex) when (ex is SourceOperationException or IOException)
            {
                results.Add(new DoctorCheckResult(
                    Category,
                    "sources.file",
                    DoctorCheckStatus.Fail,
                    $"Sources file '{sourcesPath}' is invalid: {ex.Message}",
                    Remediation: $"Fix malformed JSON in '{sourcesPath}' or remove it to regenerate the default nuget.org entry.",
                    Details: new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = sourcesPath }));
                return results;
            }
        }

        // 2. Include opt-in nuget.config sources when enabled.
        try
        {
            var nugetConfig = _nuGetConfigReader.LoadIfEnabled(
                context.Host,
                context.Configuration,
                context.Options.NuGetConfigPath,
                context.GetEnvironmentVariable);

            if (nugetConfig.IsEnabled)
            {
                var seen = new HashSet<string>(sources.Select(static s => s.Name), StringComparer.OrdinalIgnoreCase);
                foreach (var s in nugetConfig.Sources)
                {
                    if (seen.Add(s.Name))
                    {
                        sources.Add(s);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is SourceOperationException or IOException)
        {
            results.Add(new DoctorCheckResult(
                Category,
                "sources.nuget-config",
                DoctorCheckStatus.Fail,
                $"Failed to load opt-in nuget.config: {ex.Message}",
                Remediation: "Verify the path passed to '--nuget-config' or '<PREFIX>NUGET_CONFIG'."));
        }

        // 3. Probe each source.
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var check = await ProbeSourceAsync(source, context, cancellationToken).ConfigureAwait(false);
            results.Add(check);
        }

        return results;
    }

    private async Task<DoctorCheckResult> ProbeSourceAsync(
        PluginSourceEntry source,
        DoctorContext context,
        CancellationToken cancellationToken)
    {
        var checkName = $"source.{source.Name}";
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = source.Name,
            ["url"] = source.Url,
            ["enabled"] = source.Enabled ? "true" : "false",
        };

        if (!source.Enabled)
        {
            details["skipped"] = "disabled";
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Pass,
                $"Source '{source.Name}' is disabled (skipped).",
                Details: details);
        }

        if (source.IsLocalDirectory)
        {
            return ProbeLocalDirectorySource(checkName, source, details);
        }

        if (context.Options.SkipNetwork)
        {
            details["skipped"] = "skip-network";
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Pass,
                $"Source '{source.Name}' ({source.Url}) connectivity probe skipped (--skip-network).",
                Details: details);
        }

        return await ProbeHttpSourceAsync(checkName, source, context, details, cancellationToken).ConfigureAwait(false);
    }

    private DoctorCheckResult ProbeLocalDirectorySource(
        string checkName,
        PluginSourceEntry source,
        Dictionary<string, string> details)
    {
        if (!Directory.Exists(source.Url))
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Local directory source '{source.Name}' path '{source.Url}' does not exist.",
                Remediation: $"Create '{source.Url}' or disable/remove the source with 'source disable {source.Name}'.",
                Details: details);
        }

        try
        {
            _ = Directory.EnumerateFileSystemEntries(source.Url).Take(1).ToArray();
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Pass,
                $"Local directory source '{source.Name}' ({source.Url}) is accessible.",
                Details: details);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Local directory source '{source.Name}' ({source.Url}) is not readable: {ex.Message}",
                Remediation: $"Verify read permissions on '{source.Url}'.",
                Details: details);
        }
    }

    private async Task<DoctorCheckResult> ProbeHttpSourceAsync(
        string checkName,
        PluginSourceEntry source,
        DoctorContext context,
        Dictionary<string, string> details,
        CancellationToken cancellationToken)
    {
        using var diagSink = new StringWriter();
        AuthenticatedSourceRepository authRepo;
        try
        {
            authRepo = _repositoryFactory.Create(
                source,
                context.Paths,
                context.Host,
                context.Configuration,
                diagSink,
                new SourceCredentialResolveOptions { NuGetConfigPath = context.Options.NuGetConfigPath },
                context.GetEnvironmentVariable,
                context.InnerHttpMessageHandler);
        }
        catch (Exception ex) when (ex is SourceOperationException or IOException)
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Failed to resolve credentials for source '{source.Name}': {ex.Message}",
                Remediation: $"Reconfigure credentials for '{source.Name}' using '--secret-ref env:<VAR>' or environment variables.",
                Details: details);
        }

        var timeout = TimeSpan.FromSeconds(Math.Max(1, context.Options.TimeoutSeconds));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            var httpResource = await authRepo.Repository
                .GetResourceAsync<HttpHandlerResource>(timeoutCts.Token)
                .ConfigureAwait(false);

            if (httpResource is null)
            {
                return new DoctorCheckResult(
                    Category,
                    checkName,
                    DoctorCheckStatus.Fail,
                    $"Source '{source.Name}' ({source.Url}) does not provide an HTTP handler resource.",
                    Details: details);
            }

            using var client = new HttpClient(httpResource.MessageHandler, disposeHandler: false);
            using var request = new HttpRequestMessage(HttpMethod.Get, source.Url);
            using var response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            var statusNum = (int)response.StatusCode;
            details["httpStatus"] = statusNum.ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (response.IsSuccessStatusCode)
            {
                return new DoctorCheckResult(
                    Category,
                    checkName,
                    DoctorCheckStatus.Pass,
                    $"Source '{source.Name}' ({source.Url}) is reachable (HTTP {statusNum}).",
                    Details: details);
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var normalized = PluginSourceStore.NormalizeNameForEnv(source.Name);
                var prefix = context.Host.EnvironmentVariablePrefix.EndsWith('_')
                    ? context.Host.EnvironmentVariablePrefix
                    : $"{context.Host.EnvironmentVariablePrefix}_";

                var reason = response.StatusCode == HttpStatusCode.Unauthorized ? "Unauthorized" : "Forbidden";
                return new DoctorCheckResult(
                    Category,
                    checkName,
                    DoctorCheckStatus.Fail,
                    $"Source '{source.Name}' ({source.Url}) rejected authentication with HTTP {statusNum} {reason}.",
                    Remediation: $"Configure valid credentials via '{prefix}SOURCE_{normalized}_PASSWORD' / '_TOKEN' / '_API_KEY', 'source add --secret-ref env:<VAR>', or '--password-stdin'.",
                    Details: details);
            }

            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Source '{source.Name}' ({source.Url}) returned HTTP {statusNum} ({response.ReasonPhrase}).",
                Remediation: $"Verify the feed URL '{source.Url}' or disable the source with 'source disable {source.Name}'.",
                Details: details);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            details["timeoutSeconds"] = context.Options.TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Source '{source.Name}' ({source.Url}) timed out after {context.Options.TimeoutSeconds}s.",
                Remediation: "Check network/proxy connectivity, increase '--timeout', or run with '--skip-network'.",
                Details: details);
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or IOException)
        {
            var sanitized = NuGetPluginClient.SanitizeSecrets(ex.Message, authRepo.Credential, explicitSecret: null);
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Source '{source.Name}' ({source.Url}) is unreachable: {sanitized}",
                Remediation: "Check network/DNS connectivity or run with '--skip-network' for offline diagnostics.",
                Details: details);
        }
    }
}
