using Dotrack.Plugins.Registry;
using Dotrack.Plugins.Sources;

namespace Dotrack.Plugins.Diagnostics;

/// <summary>
/// Executes all registered <see cref="IDoctorCheck"/> modules in deterministic order and builds a <see cref="DoctorReport"/>.
/// Strictly read-only with respect to plugin loading (never instantiates any <see cref="System.Runtime.Loader.AssemblyLoadContext"/>).
/// </summary>
public sealed class DoctorRunner
{
    private readonly IReadOnlyList<IDoctorCheck> _checks;

    /// <summary>
    /// Initializes a new instance of the <see cref="DoctorRunner"/> class with the 5 standard built-in checks
    /// or a custom check sequence.
    /// </summary>
    public DoctorRunner(IEnumerable<IDoctorCheck>? checks = null)
    {
        _checks = checks?.ToArray() ?? CreateDefaultChecks();
    }

    /// <summary>
    /// Creates the default ordered set of 5 built-in Dotrack diagnostic checks.
    /// </summary>
    public static IReadOnlyList<IDoctorCheck> CreateDefaultChecks(
        IFilePermissionProvider? permissionProvider = null,
        PluginSourceStore? sourceStore = null,
        NuGetConfigSourceReader? nuGetConfigReader = null,
        AuthenticatedSourceRepositoryFactory? repositoryFactory = null,
        PluginRegistryStore? registryStore = null,
        string? bundledPluginsDirectory = null,
        string? bundledDefaultsDirectory = null)
    {
        return
        [
            new EnvironmentAndPathsDoctorCheck(permissionProvider, bundledPluginsDirectory, bundledDefaultsDirectory),
            new ConfigurationDoctorCheck(),
            new SourcesDoctorCheck(sourceStore, nuGetConfigReader, repositoryFactory),
            new PluginsIntegrityDoctorCheck(registryStore, bundledPluginsDirectory),
            new CommandIndexDoctorCheck(registryStore, bundledPluginsDirectory),
        ];
    }

    /// <summary>
    /// Runs every registered <see cref="IDoctorCheck"/> and returns the aggregated <see cref="DoctorReport"/>.
    /// </summary>
    public async Task<DoctorReport> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var allResults = new List<DoctorCheckResult>();
        foreach (var check in _checks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checkResults = await check.RunAsync(context, cancellationToken).ConfigureAwait(false);
            allResults.AddRange(checkResults);
        }

        return new DoctorReport(
            context.Host.ApplicationName,
            context.Host.Version,
            context.Host.HostApiVersion.ToString(),
            context.HostTargetFramework,
            context.Options.Strict,
            allResults);
    }
}
