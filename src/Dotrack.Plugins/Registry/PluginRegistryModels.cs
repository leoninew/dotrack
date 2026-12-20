using System.Text.Json.Serialization;
using Dotrack.Plugins.Manifest;

namespace Dotrack.Plugins.Registry;

/// <summary>
/// Indicates how a plugin was registered into the Dotrack host.
/// </summary>
public enum PluginInstallKind
{
    /// <summary>Unpacked into a versioned directory under <c>&lt;PluginsDirectory&gt;/&lt;id&gt;/&lt;version&gt;/</c>.</summary>
    Installed = 0,

    /// <summary>Directly linked to a local build output directory for development debugging (<c>plugin link</c>).</summary>
    Linked = 1,

    /// <summary>Read-only plugin shipped alongside the host executable under <c>&lt;BundledPluginsDirectory&gt;/&lt;id&gt;/</c>.</summary>
    Bundled = 2,
}

/// <summary>
/// Lifecycle health status of a registered plugin.
/// </summary>
public enum PluginStatus
{
    /// <summary>Plugin is healthy and eligible for on-demand activation.</summary>
    Healthy = 0,

    /// <summary>Plugin has been explicitly disabled by the user.</summary>
    Disabled = 1,

    /// <summary>Plugin failed validation, integrity verification, loading, or initialization and is isolated.</summary>
    Degraded = 2,
}

/// <summary>
/// Root schema for <c>&lt;DataDir&gt;/plugins.json</c>.
/// </summary>
public sealed class PluginRegistryDocument
{
    /// <summary>The current registry document schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets all registered plugin entries.</summary>
    [JsonPropertyName("plugins")]
    public List<PluginRegistryEntry> Plugins { get; set; } = [];
}

/// <summary>
/// Persistent metadata describing an installed or linked plugin in <c>plugins.json</c>.
/// </summary>
public sealed class PluginRegistryEntry
{
    /// <summary>Gets or sets the unique plugin package identifier.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the plugin semantic version.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the plugin was installed from a package or linked to a local directory.</summary>
    [JsonPropertyName("installKind")]
    public PluginInstallKind InstallKind { get; set; } = PluginInstallKind.Installed;

    /// <summary>Gets or sets the full directory path containing the plugin's <c>dotrack-plugin.json</c> and payload.</summary>
    [JsonPropertyName("installPath")]
    public string InstallPath { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the plugin is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the current health status.</summary>
    [JsonPropertyName("status")]
    public PluginStatus Status { get; set; } = PluginStatus.Healthy;

    /// <summary>Gets or sets the diagnostic failure reason when <see cref="Status"/> is <see cref="PluginStatus.Degraded"/>.</summary>
    [JsonPropertyName("degradedReason")]
    public string? DegradedReason { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the plugin was installed or linked.</summary>
    [JsonPropertyName("installedAtUtc")]
    public DateTimeOffset InstalledAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the origin source name or file path from which the plugin was installed.</summary>
    [JsonPropertyName("source")]
    public string? Source { get; set; }

    /// <summary>Gets or sets the cached top-level commands exported by this plugin.</summary>
    [JsonPropertyName("commands")]
    public List<PluginCommandEntry> Commands { get; set; } = [];

    /// <summary>
    /// Gets or sets a transient, non-persisted notice describing version precedence when both a user-installed
    /// and a read-only bundled plugin share the same identifier (e.g., <c>newer than installed 0.1.0</c> or
    /// <c>overrides bundled 0.2.0</c>).
    /// </summary>
    [JsonIgnore]
    public string? ShadowNotice { get; set; }
}

/// <summary>
/// Root schema for <c>&lt;DataDir&gt;/command-index.json</c>.
/// </summary>
public sealed class CommandIndexDocument
{
    /// <summary>The current command index schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Gets or sets the UTC timestamp when the index was last rebuilt.</summary>
    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets the active top-level plugin commands indexed for Stage 1 routing.</summary>
    [JsonPropertyName("commands")]
    public List<CommandIndexEntry> Commands { get; set; } = [];
}
