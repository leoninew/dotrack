using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Plugins.Sources;

namespace DotRack.Plugins.Commands;

/// <summary>
/// Built-in <c>source add &lt;name&gt; &lt;url&gt;</c> subcommand.
/// Never stores plaintext passwords in <c>sources.json</c> and never echoes secrets to output.
/// </summary>
[Command("add", Description = "Add a NuGet V3/V2 feed or local directory plugin source.")]
public sealed class SourceAddCommand(
    PluginSourceStore sourceStore,
    ICredentialStore credentialStore,
    ISourceInputProvider inputProvider) : CommandBase<SourceCommand>
{
    /// <summary>Gets or sets the unique source name.</summary>
    [Argument(0, "name", Description = "Unique source name.", Required = true)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the NuGet feed URL or local directory path.</summary>
    [Argument(1, "url", Description = "NuGet V3/V2 feed URL or local directory path.", Required = true)]
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the authentication scheme.</summary>
    [Option("--auth", Description = "Authentication type ('none', 'basic', 'apikey', 'bearer').")]
    public PluginSourceAuthType AuthType { get; set; } = PluginSourceAuthType.None;

    /// <summary>Gets or sets the optional non-secret username for Basic/PAT authentication.</summary>
    [Option("--username", Description = "Username for Basic or PAT authentication.")]
    public string? Username { get; set; }

    /// <summary>Gets or sets a non-secret environment reference (<c>env:&lt;VAR&gt;</c>) stored in <c>sources.json</c>.</summary>
    [Option("--secret-ref", Description = "Environment variable reference stored in sources.json (for example, 'env:CORP_NUGET_PAT').")]
    public string? SecretRef { get; set; }

    /// <summary>Gets or sets a custom HTTP header name for API Key authentication.</summary>
    [Option("--api-key-header", Description = "Custom header name for API Key auth (default: X-NuGet-ApiKey).")]
    public string? ApiKeyHeaderName { get; set; }

    /// <summary>Gets or sets a value indicating whether to read the secret from standard input and store via <see cref="ICredentialStore"/>.</summary>
    [Option("--password-stdin", Description = "Read password/token/API key from stdin and persist in the machine credential store.")]
    public bool PasswordStdin { get; set; }

    /// <summary>Gets or sets an environment variable name whose value is read and stored via <see cref="ICredentialStore"/>.</summary>
    [Option("--password-env", Description = "Read secret from an environment variable and persist in the machine credential store.")]
    public string? PasswordEnv { get; set; }

    /// <summary>Gets or sets a value indicating explicit confirmation for POSIX 0600 cleartext storage when OS keyring is unavailable.</summary>
    [Option("--store-password-in-clear-text", Description = "Allow storing secret in credentials.json (POSIX 0600) when OS keyring is unavailable.")]
    public bool StorePasswordInClearText { get; set; }

    /// <summary>Gets or sets the NuGet protocol version (2 or 3).</summary>
    [Option("--protocol", Description = "NuGet feed protocol version (2 or 3, default: 3).")]
    public int ProtocolVersion { get; set; } = 3;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (PasswordStdin && !string.IsNullOrWhiteSpace(PasswordEnv))
        {
            throw new CommandUsageException(
                "Specify either '--password-stdin' or '--password-env', not both.",
                "source add",
                "--password-stdin");
        }

        if (!string.IsNullOrWhiteSpace(SecretRef) && (PasswordStdin || !string.IsNullOrWhiteSpace(PasswordEnv)))
        {
            throw new CommandUsageException(
                "Cannot combine '--secret-ref' with '--password-stdin' or '--password-env'.",
                "source add",
                "--secret-ref");
        }

        try
        {
            var effectiveAuth = AuthType;
            string? secretToStore = null;
            string? effectiveSecretRef = null;

            if (!string.IsNullOrWhiteSpace(SecretRef))
            {
                effectiveSecretRef = PluginSourceStore.ValidateSecretRef(SecretRef);
                if (effectiveAuth == PluginSourceAuthType.None)
                {
                    effectiveAuth = !string.IsNullOrWhiteSpace(ApiKeyHeaderName)
                        ? PluginSourceAuthType.ApiKey
                        : PluginSourceAuthType.Basic;
                }
            }
            else if (PasswordStdin || !string.IsNullOrWhiteSpace(PasswordEnv))
            {
                secretToStore = ReadSecretInput();
                if (effectiveAuth == PluginSourceAuthType.None)
                {
                    effectiveAuth = !string.IsNullOrWhiteSpace(ApiKeyHeaderName)
                        ? PluginSourceAuthType.ApiKey
                        : PluginSourceAuthType.Basic;
                }

                effectiveSecretRef = $"store:{Name.Trim()}";
            }

            var normalizedUrl = NormalizeSourceLocation(Url);
            var entry = new PluginSourceEntry
            {
                Name = Name.Trim(),
                Url = normalizedUrl,
                Enabled = true,
                ProtocolVersion = ProtocolVersion,
                AuthType = effectiveAuth,
                Username = Username,
                SecretRef = effectiveSecretRef,
                ApiKeyHeaderName = ApiKeyHeaderName,
                AddedAtUtc = DateTimeOffset.UtcNow,
            };

            // Validate uniqueness, URL, protocol, and secretRef BEFORE modifying credentialStore so existing credentials are never clobbered.
            sourceStore.ValidateNewEntry(context.Paths, entry);

            if (secretToStore is not null)
            {
                credentialStore.Save(
                    context.Paths,
                    entry.Name,
                    new StoredCredential(Username, secretToStore, effectiveAuth, ApiKeyHeaderName),
                    StorePasswordInClearText,
                    context.Output.StandardError);
            }

            try
            {
                sourceStore.Add(context.Paths, entry);
            }
            catch
            {
                if (secretToStore is not null)
                {
                    credentialStore.Remove(context.Paths, entry.Name);
                }

                throw;
            }

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    entry.Name,
                    entry.Url,
                    entry.Enabled,
                    entry.ProtocolVersion,
                    entry.AuthType,
                    entry.Username,
                    entry.SecretRef,
                    entry.ApiKeyHeaderName,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Added source '{entry.Name}' ({entry.Url}) [auth: {entry.AuthType}].");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (SourceOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }

    private string ReadSecretInput()
    {
        if (PasswordStdin)
        {
            var raw = inputProvider.StandardInput.ReadToEnd();
            var secret = raw.TrimEnd('\r', '\n');
            if (string.IsNullOrEmpty(secret))
            {
                throw new SourceOperationException("No secret was provided on standard input for '--password-stdin'.");
            }

            return secret;
        }

        var envName = PasswordEnv!.Trim();
        var envValue = inputProvider.GetEnvironmentVariable(envName);
        if (string.IsNullOrEmpty(envValue))
        {
            throw new SourceOperationException($"Environment variable '{envName}' specified by '--password-env' is not set or empty.");
        }

        return envValue;
    }

    private static string NormalizeSourceLocation(string rawUrl)
    {
        var trimmed = rawUrl.Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(trimmed))
        {
            return trimmed;
        }

        return Path.GetFullPath(trimmed);
    }
}
