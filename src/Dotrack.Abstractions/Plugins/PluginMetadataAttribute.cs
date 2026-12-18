namespace Dotrack.Abstractions.Plugins;

/// <summary>
/// Supplies descriptive and compatibility metadata for a Dotrack plugin on its assembly or entry class.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class PluginMetadataAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginMetadataAttribute"/> class.
    /// </summary>
    public PluginMetadataAttribute()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginMetadataAttribute"/> class with an explicit plugin identifier.
    /// </summary>
    /// <param name="id">The unique plugin package identifier.</param>
    public PluginMetadataAttribute(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id.Trim();
    }

    /// <summary>
    /// Gets or sets the unique plugin package identifier.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the human-friendly display name of the plugin.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>
    /// Gets or sets a concise description of the plugin's functionality.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the targeted host API version string (for example, <c>"0.1"</c>).
    /// </summary>
    public string? HostApiVersion { get; set; }

    /// <summary>
    /// Gets or sets the minimum compatible host semantic version string (for example, <c>"0.1.0"</c>).
    /// </summary>
    public string? MinHostVersion { get; set; }

    /// <summary>
    /// Gets or sets the plugin authors.
    /// </summary>
    public string[] Authors { get; set; } = [];
}
