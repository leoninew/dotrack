using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Plugins.Diagnostics;
using DotRack.Plugins.Sources;

namespace DotRack.Plugins.Commands;

/// <summary>
/// Built-in <c>dotrack doctor</c> command performing full-chain read-only diagnostics without loading any business plugin ALC.
/// </summary>
[Command("doctor", Description = "Diagnose host environment, configuration, NuGet sources, plugin integrity, and command index.")]
public sealed class DoctorCommand(
    DoctorRunner runner,
    ISourceInputProvider inputProvider) : CommandBase
{
    /// <summary>Gets or sets a value indicating whether HTTP(S) source connectivity probes are skipped.</summary>
    [Option("--skip-network", Description = "Skip HTTP/HTTPS NuGet source connectivity probes.")]
    public bool SkipNetwork { get; set; }

    /// <summary>Gets or sets a value indicating whether warnings escalate the exit code to 1.</summary>
    [Option("--strict", Description = "Treat warnings as errors (return exit code 1 when any check warns).")]
    public bool Strict { get; set; }

    /// <summary>Gets or sets the per-source network probe timeout in seconds (must be &gt;= 1, default: 15).</summary>
    [Option("--timeout", Description = "Network probe timeout in seconds (must be >= 1, default: 15).")]
    public int TimeoutSeconds { get; set; } = DoctorRunOptions.DefaultTimeoutSeconds;

    /// <summary>Gets or sets an optional opt-in <c>nuget.config</c> file path.</summary>
    [Option("--nuget-config", Description = "Opt-in path to a standard nuget.config file.")]
    public string? NuGetConfigPath { get; set; }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (TimeoutSeconds < 1)
        {
            throw new CommandUsageException(
                $"Invalid '--timeout' value '{TimeoutSeconds}'. Timeout must be at least 1 second.",
                "doctor",
                "--timeout");
        }

        var doctorContext = new DoctorContext
        {
            Paths = context.Paths,
            Host = context.Host,
            Configuration = context.Configuration,
            GetEnvironmentVariable = inputProvider.GetEnvironmentVariable,
            Options = new DoctorRunOptions
            {
                SkipNetwork = SkipNetwork,
                Strict = Strict,
                TimeoutSeconds = TimeoutSeconds,
                NuGetConfigPath = NuGetConfigPath,
                ActiveProfile = context.ActiveProfile,
            },
        };

        var report = await runner.RunAsync(doctorContext, cancellationToken).ConfigureAwait(false);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                report.ApplicationName,
                report.HostVersion,
                report.HostApiVersion,
                report.TargetFramework,
                report.Strict,
                Healthy = report.IsHealthy,
                Summary = new
                {
                    Pass = report.PassCount,
                    Warn = report.WarnCount,
                    Fail = report.FailCount,
                    Total = report.Checks.Count,
                },
                Checks = report.Checks.Select(static c => new
                {
                    c.Category,
                    c.Name,
                    Status = c.Status.ToString().ToLowerInvariant(),
                    c.Message,
                    c.Remediation,
                    c.Details,
                }).ToArray(),
            });
            return report.ExitCode;
        }

        context.Output.WriteResultLine(
            $"{report.ApplicationName} Doctor ({report.HostVersion}, API {report.HostApiVersion}, {report.TargetFramework})");
        foreach (var check in report.Checks)
        {
            var tag = check.Status switch
            {
                DoctorCheckStatus.Pass => "PASS",
                DoctorCheckStatus.Warn => "WARN",
                DoctorCheckStatus.Fail => "FAIL",
                _ => check.Status.ToString().ToUpperInvariant(),
            };
            context.Output.WriteResultLine($"[{tag}] [{check.Category}] {check.Name}: {check.Message}");
            if (!string.IsNullOrWhiteSpace(check.Remediation))
            {
                context.Output.WriteResultLine($"       Fix: {check.Remediation}");
            }
        }

        context.Output.WriteResultLine(
            $"Summary: {report.PassCount} passed, {report.WarnCount} warning(s), {report.FailCount} failed{(report.Strict ? " (strict mode)" : string.Empty)}.");

        return report.ExitCode;
    }
}
