namespace DotRack.Plugins.Diagnostics;

/// <summary>
/// Modular read-only health check executed by <see cref="DoctorRunner"/> without loading any business plugin ALC.
/// </summary>
public interface IDoctorCheck
{
    /// <summary>Gets the logical diagnostic category (for example, <c>"environment"</c>, <c>"configuration"</c>, <c>"sources"</c>, <c>"plugins"</c>, <c>"command-index"</c>).</summary>
    string Category { get; }

    /// <summary>Executes the diagnostic check against <paramref name="context"/>.</summary>
    Task<IReadOnlyList<DoctorCheckResult>> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default);
}
