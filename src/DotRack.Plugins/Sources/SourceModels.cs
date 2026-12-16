using System.Text.Json.Serialization;

namespace DotRack.Plugins.Sources;

/// <summary>
/// Supported authentication schemes for NuGet plugin sources.
/// </summary>
public enum PluginSourceAuthType
{
    /// <summary>Anonymous access without credentials.</summary>
    None = 0,

    /// <summary>HTTP Basic / Personal Access Token authentication.</summary>
    Basic = 1,

    /// <summary>API Key header authentication (defaults to <c>X-NuGet-ApiKey</c>).</summary>
    ApiKey = 2,

    /// <summary>HTTP Bearer token authentication (<c>Authorization: Bearer &lt;token&gt;</c>).</summary>
    Bearer = 3,
}

/// <summary>
/// Root JSON document persisted at <c>&lt;ConfigDir&gt;/sources.json</c>.
/// Must never contain plaintext secrets.
/// </summary>
public sealed class PluginSourceDocument
{
    /// <summary>Current schema version for <c>sources.json</c>.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the list of configured plugin sources.</summary>
    [JsonPropertyName("sources")]
    public List<PluginSourceEntry> Sources { get; set; } = [];
}

/// <summary>
/// Metadata describing a single DotRack-managed or <c>nuget.config</c>-discovered NuGet source.
/// Plaintext passwords/tokens/API keys are strictly forbidden in this model.
/// </summary>
public sealed class PluginSourceEntry
{
    /// <summary>Default header name used when <see cref="AuthType"/> is <see cref="PluginSourceAuthType.ApiKey"/>.</summary>
    public const string DefaultApiKeyHeaderName = "X-NuGet-ApiKey";

    /// <summary>Gets or sets the unique source name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the NuGet V3/V2 feed URL or local directory path.</summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the source is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the NuGet feed protocol version (<c>2</c> or <c>3</c>).</summary>
    [JsonPropertyName("protocolVersion")]
    public int ProtocolVersion { get; set; } = 3;

    /// <summary>Gets or sets the configured authentication type.</summary>
    [JsonPropertyName("authType")]
    public PluginSourceAuthType AuthType { get; set; } = PluginSourceAuthType.None;

    /// <summary>Gets or sets the optional non-secret username (for Basic/PAT authentication).</summary>
    [JsonPropertyName("username")]
    public string? Username { get; set; }

    /// <summary>
    /// Gets or sets a non-secret credential reference (strictly <c>env:&lt;VAR&gt;</c> or <c>store:&lt;name&gt;</c>).
    /// Never stores raw passwords, tokens, or API keys.
    /// </summary>
    [JsonPropertyName("secretRef")]
    public string? SecretRef { get; set; }

    /// <summary>Gets or sets the custom HTTP header name for API Key authentication.</summary>
    [JsonPropertyName("apiKeyHeaderName")]
    public string? ApiKeyHeaderName { get; set; }

    /// <summary>Gets or sets the UTC timestamp when this source was added.</summary>
    [JsonPropertyName("addedAtUtc")]
    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets a value indicating whether this entry was loaded from optional <c>nuget.config</c> fallback.</summary>
    [JsonIgnore]
    public bool IsFromNuGetConfig { get; set; }

    /// <summary>Gets a value indicating whether <see cref="Url"/> points to a local directory rather than an HTTP/HTTPS endpoint.</summary>
    [JsonIgnore]
    public bool IsLocalDirectory =>
        !Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
        !Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Exception thrown for NuGet source management or credential storage failures.
/// Messages must never contain plaintext secrets.
/// </summary>
public sealed class SourceOperationException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SourceOperationException"/> class.</summary>
    public SourceOperationException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SourceOperationException"/> class with a message.</summary>
    public SourceOperationException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SourceOperationException"/> class with a message and inner exception.</summary>
    public SourceOperationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
