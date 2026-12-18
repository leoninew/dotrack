namespace Dotrack.Plugins;

/// <summary>
/// Configuration options governing Dotrack plugin runtime behavior.
/// </summary>
public sealed class PluginHostOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether plugin discovery and loading are enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether collectible <c>AssemblyLoadContext</c> instances are used.
    /// Defaults to <see langword="false"/> for standard short-lived CLI invocations.
    /// </summary>
    public bool UseCollectibleLoadContext { get; set; }

    /// <summary>
    /// Gets or sets an optional default NuGet source URL for white-label hosts.
    /// </summary>
    public string? DefaultSourceUrl { get; set; }
}
