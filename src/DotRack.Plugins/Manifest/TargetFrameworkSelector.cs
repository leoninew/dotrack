namespace DotRack.Plugins.Manifest;

/// <summary>
/// Result of selecting a compatible target framework entry from a <see cref="PluginManifest"/>.
/// </summary>
public sealed class TargetSelectionResult
{
    private TargetSelectionResult(
        bool isSuccess,
        string? selectedTargetFramework,
        PluginTargetEntry? target,
        string? errorMessage)
    {
        IsSuccess = isSuccess;
        SelectedTargetFramework = selectedTargetFramework;
        Target = target;
        ErrorMessage = errorMessage;
    }

    /// <summary>Gets a value indicating whether a compatible target was found.</summary>
    public bool IsSuccess { get; }

    /// <summary>Gets the selected target framework moniker (for example, <c>"net10.0"</c> or <c>"net8.0"</c>).</summary>
    public string? SelectedTargetFramework { get; }

    /// <summary>Gets the selected <see cref="PluginTargetEntry"/> when <see cref="IsSuccess"/> is true.</summary>
    public PluginTargetEntry? Target { get; }

    /// <summary>Gets an actionable diagnostic message when selection fails.</summary>
    public string? ErrorMessage { get; }

    /// <summary>Creates a successful selection result.</summary>
    public static TargetSelectionResult Success(string tfm, PluginTargetEntry target)
        => new(true, tfm, target, null);

    /// <summary>Creates a failed selection result.</summary>
    public static TargetSelectionResult Failure(string errorMessage)
        => new(false, null, null, errorMessage);
}

/// <summary>
/// Selects the best compatible plugin target framework for a given host runtime TFM:
/// <c>net10.0</c> prefers <c>net10.0</c> with fallback to <c>net8.0</c>;
/// <c>net8.0</c> accepts only <c>net8.0</c> and reports a clear .NET 10 upgrade message for <c>net10.0</c>-only plugins.
/// </summary>
public static class TargetFrameworkSelector
{
    /// <summary>
    /// Gets the current host runtime target framework moniker (<c>"net10.0"</c> or <c>"net8.0"</c>).
    /// </summary>
    public static string CurrentHostTargetFramework
    {
        get
        {
#if NET10_0_OR_GREATER
            return "net10.0";
#else
            return "net8.0";
#endif
        }
    }

    /// <summary>
    /// Selects a compatible target entry for the current runtime TFM.
    /// </summary>
    public static TargetSelectionResult SelectForCurrentHost(PluginManifest manifest)
        => Select(manifest, CurrentHostTargetFramework);

    /// <summary>
    /// Selects a compatible target entry for <paramref name="hostTargetFramework"/>.
    /// </summary>
    public static TargetSelectionResult Select(PluginManifest manifest, string hostTargetFramework)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostTargetFramework);

        var normalizedHost = hostTargetFramework.Trim().ToLowerInvariant();
        if (manifest.Targets is null || manifest.Targets.Count == 0)
        {
            return TargetSelectionResult.Failure($"Plugin '{manifest.Id}' does not declare any target frameworks.");
        }

        if (string.Equals(normalizedHost, "net10.0", StringComparison.OrdinalIgnoreCase))
        {
            if (manifest.Targets.TryGetValue("net10.0", out var net10Target))
            {
                return TargetSelectionResult.Success("net10.0", net10Target);
            }

            if (manifest.Targets.TryGetValue("net8.0", out var net8Fallback))
            {
                return TargetSelectionResult.Success("net8.0", net8Fallback);
            }
        }
        else if (string.Equals(normalizedHost, "net8.0", StringComparison.OrdinalIgnoreCase))
        {
            if (manifest.Targets.TryGetValue("net8.0", out var net8Target))
            {
                return TargetSelectionResult.Success("net8.0", net8Target);
            }

            if (manifest.Targets.ContainsKey("net10.0"))
            {
                return TargetSelectionResult.Failure(
                    $"Plugin '{manifest.Id}' targets only 'net10.0' and requires the .NET 10 runtime; current host is running on 'net8.0'.");
            }
        }
        else if (manifest.Targets.TryGetValue(normalizedHost, out var exactTarget))
        {
            return TargetSelectionResult.Success(normalizedHost, exactTarget);
        }

        var available = string.Join(", ", manifest.Targets.Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase));
        return TargetSelectionResult.Failure(
            $"Plugin '{manifest.Id}' does not provide a compatible target for host '{hostTargetFramework}'. Available targets: {available}.");
    }
}
