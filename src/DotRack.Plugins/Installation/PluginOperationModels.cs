using DotRack.Plugins.Manifest;
using DotRack.Plugins.Registry;

namespace DotRack.Plugins.Installation;

/// <summary>
/// Exception thrown when a local plugin installation, linking, state transition, or uninstallation fails.
/// </summary>
public sealed class PluginOperationException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PluginOperationException"/> class.</summary>
    public PluginOperationException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginOperationException"/> class with a message.</summary>
    public PluginOperationException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginOperationException"/> class with a message and inner exception.</summary>
    public PluginOperationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginOperationException"/> class with plugin context.</summary>
    public PluginOperationException(string message, string? pluginId, Exception? innerException = null)
        : base(message, innerException)
    {
        PluginId = pluginId;
    }

    /// <summary>Gets the plugin identifier associated with this failure, if known.</summary>
    public string? PluginId { get; }
}

/// <summary>
/// Result returned by offline installation or local directory linking operations.
/// </summary>
public sealed record PluginInstallResult(
    PluginRegistryEntry Entry,
    PluginManifest Manifest,
    IReadOnlyList<string> Warnings,
    bool WasUpgrade = false,
    string? PreviousVersion = null);

/// <summary>
/// Detailed view returned by <see cref="LocalPluginManager.GetInfo"/>.
/// </summary>
public sealed record PluginInfoResult(
    PluginRegistryEntry Entry,
    PluginManifest? Manifest,
    string? ManifestLoadError);

/// <summary>
/// Result returned by <see cref="LocalPluginManager.Uninstall"/>.
/// </summary>
public sealed record PluginUninstallResult(
    PluginRegistryEntry RemovedEntry,
    bool DeletedInstallDirectory,
    IReadOnlyList<string> Warnings,
    int CleanedHistoricalDirectories = 0,
    int CleanedCacheFiles = 0);
