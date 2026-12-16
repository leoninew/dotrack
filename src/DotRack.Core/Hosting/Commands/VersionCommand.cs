using System.Runtime.InteropServices;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;

namespace DotRack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>version</c> command reporting host version, target framework, host API version, and OS/architecture.
/// </summary>
[Command("version", Description = "Show host and runtime version information.")]
public sealed class VersionCommand : CommandBase
{
#if NET10_0_OR_GREATER
    private const string TargetFrameworkName = "net10.0";
#elif NET8_0_OR_GREATER
    private const string TargetFrameworkName = "net8.0";
#else
    private const string TargetFrameworkName = "unknown";
#endif

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(WriteVersion(context));
    }

    internal static int WriteVersion(ICommandContext context)
    {
        var payload = new VersionPayload(
            context.Host.ApplicationName,
            context.Host.CommandName,
            context.Host.Version,
            context.Host.HostApiVersion.ToString(),
            TargetFrameworkName,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString());

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(payload);
            return ExitCodes.Success;
        }

        context.Output.WriteResultLine($"{payload.ApplicationName} ({payload.CommandName}) {payload.Version}");
        context.Output.WriteResultLine($"Host API Version : {payload.HostApiVersion}");
        context.Output.WriteResultLine($"Target Framework : {payload.TargetFramework}");
        context.Output.WriteResultLine($"Runtime          : {payload.RuntimeFramework}");
        context.Output.WriteResultLine($"OS               : {payload.OsDescription} ({payload.OsArchitecture})");
        return ExitCodes.Success;
    }

    private sealed record VersionPayload(
        string ApplicationName,
        string CommandName,
        string Version,
        string HostApiVersion,
        string TargetFramework,
        string RuntimeFramework,
        string OsDescription,
        string OsArchitecture);
}
