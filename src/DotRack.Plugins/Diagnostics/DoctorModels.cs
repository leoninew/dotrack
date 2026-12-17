using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Host;
using DotRack.Plugins.Manifest;
using Microsoft.Extensions.Configuration;

namespace DotRack.Plugins.Diagnostics;

/// <summary>
/// Severity outcome of an individual <c>dotrack doctor</c> check.
/// </summary>
public enum DoctorCheckStatus
{
    /// <summary>Check passed (or was intentionally skipped).</summary>
    Pass = 0,

    /// <summary>Non-fatal warning; returns exit code <c>0</c> unless <c>--strict</c> is enabled.</summary>
    Warn = 1,

    /// <summary>Serious health failure; causes <c>doctor</c> to return exit code <c>1</c>.</summary>
    Fail = 2,
}

/// <summary>
/// Single diagnostic finding produced by an <see cref="IDoctorCheck"/>.
/// </summary>
public sealed record DoctorCheckResult(
    string Category,
    string Name,
    DoctorCheckStatus Status,
    string Message,
    string? Remediation = null,
    IReadOnlyDictionary<string, string>? Details = null);

/// <summary>
/// Options controlling a <c>dotrack doctor</c> diagnostic run.
/// </summary>
public sealed class DoctorRunOptions
{
    /// <summary>Default HTTP probe timeout in seconds.</summary>
    public const int DefaultTimeoutSeconds = 15;

    /// <summary>Gets or sets a value indicating whether HTTP(S) source connectivity probes are skipped.</summary>
    public bool SkipNetwork { get; init; }

    /// <summary>Gets or sets a value indicating whether warnings escalate the exit code to <c>1</c>.</summary>
    public bool Strict { get; init; }

    /// <summary>Gets or sets the per-source HTTP probe timeout in seconds (must be <c>&gt;= 1</c>).</summary>
    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;

    /// <summary>Gets or sets an optional opt-in <c>nuget.config</c> file path.</summary>
    public string? NuGetConfigPath { get; init; }

    /// <summary>Gets or sets the active profile name requested via CLI/env (if any).</summary>
    public string? ActiveProfile { get; init; }
}

/// <summary>
/// Read-only execution context passed to every <see cref="IDoctorCheck"/>.
/// </summary>
public sealed class DoctorContext
{
    /// <summary>Gets required resolved host paths.</summary>
    public required IHostPaths Paths { get; init; }

    /// <summary>Gets required host metadata.</summary>
    public required IHostMetadata Host { get; init; }

    /// <summary>Gets optional layered configuration.</summary>
    public IConfiguration? Configuration { get; init; }

    /// <summary>Gets diagnostic run options.</summary>
    public required DoctorRunOptions Options { get; init; }

    /// <summary>Gets the injectable environment variable lookup.</summary>
    public Func<string, string?> GetEnvironmentVariable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Gets the target framework of the current host (overridable in tests).</summary>
    public string HostTargetFramework { get; init; } = TargetFrameworkSelector.CurrentHostTargetFramework;

    /// <summary>Gets an optional inner <see cref="HttpMessageHandler"/> for isolated unit tests.</summary>
    public HttpMessageHandler? InnerHttpMessageHandler { get; init; }
}

/// <summary>
/// Aggregated diagnostic report emitted by <see cref="DoctorRunner"/>.
/// </summary>
public sealed record DoctorReport(
    string ApplicationName,
    string HostVersion,
    string HostApiVersion,
    string TargetFramework,
    bool Strict,
    IReadOnlyList<DoctorCheckResult> Checks)
{
    /// <summary>Gets the number of passing checks.</summary>
    public int PassCount => Checks.Count(static c => c.Status == DoctorCheckStatus.Pass);

    /// <summary>Gets the number of warning checks.</summary>
    public int WarnCount => Checks.Count(static c => c.Status == DoctorCheckStatus.Warn);

    /// <summary>Gets the number of failing checks.</summary>
    public int FailCount => Checks.Count(static c => c.Status == DoctorCheckStatus.Fail);

    /// <summary>Gets a value indicating whether any check failed.</summary>
    public bool HasFailures => FailCount > 0;

    /// <summary>Gets a value indicating whether any check emitted a warning.</summary>
    public bool HasWarnings => WarnCount > 0;

    /// <summary>Gets a value indicating whether the overall report is considered healthy under <see cref="Strict"/>.</summary>
    public bool IsHealthy => FailCount == 0 && (!Strict || WarnCount == 0);

    /// <summary>Gets the standard DotRack exit code for this report (<c>0</c> healthy, <c>1</c> unhealthy).</summary>
    public int ExitCode => IsHealthy ? ExitCodes.Success : ExitCodes.RuntimeError;
}
