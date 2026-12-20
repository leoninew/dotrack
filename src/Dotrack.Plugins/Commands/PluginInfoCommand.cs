using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin info &lt;id&gt;</c> subcommand showing detailed registry and manifest metadata for a plugin.
/// </summary>
[Command("info", Description = "Show detailed metadata, targets, commands, and health status for a plugin.")]
public sealed class PluginInfoCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the plugin identifier to inspect.</summary>
    [Argument(0, "id", Description = "The plugin identifier.", Required = true)]
    public string PluginId { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var info = manager.GetInfo(context.Paths, PluginId);
            var entry = info.Entry;
            var targets = info.Manifest?.Targets.Keys
                .OrderBy(static k => k, StringComparer.OrdinalIgnoreCase)
                .ToArray() ?? [];

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    entry.Id,
                    entry.Version,
                    DisplayName = info.Manifest?.DisplayName,
                    Description = info.Manifest?.Description,
                    HostApiVersion = info.Manifest?.HostApiVersion,
                    entry.InstallKind,
                    entry.InstallPath,
                    entry.Enabled,
                    entry.Status,
                    entry.DegradedReason,
                    entry.Source,
                    entry.InstalledAtUtc,
                    Targets = targets,
                    Commands = entry.Commands,
                    info.ManifestLoadError,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Id             : {entry.Id}");
            context.Output.WriteResultLine($"Version        : {entry.Version}");
            if (!string.IsNullOrWhiteSpace(info.Manifest?.DisplayName))
            {
                context.Output.WriteResultLine($"Display Name   : {info.Manifest.DisplayName}");
            }

            if (!string.IsNullOrWhiteSpace(info.Manifest?.Description))
            {
                context.Output.WriteResultLine($"Description    : {info.Manifest.Description}");
            }

            if (!string.IsNullOrWhiteSpace(info.Manifest?.HostApiVersion))
            {
                context.Output.WriteResultLine($"Host API       : {info.Manifest.HostApiVersion}");
            }

            context.Output.WriteResultLine($"Install Kind   : {entry.InstallKind}");
            context.Output.WriteResultLine($"Install Path   : {entry.InstallPath}");
            context.Output.WriteResultLine($"Enabled        : {entry.Enabled}");
            context.Output.WriteResultLine($"Status         : {entry.Status}");
            if (!string.IsNullOrWhiteSpace(entry.DegradedReason))
            {
                context.Output.WriteResultLine($"Degraded Reason: {entry.DegradedReason}");
            }

            if (targets.Length > 0)
            {
                context.Output.WriteResultLine($"Targets        : {string.Join(", ", targets)}");
            }

            var cmds = entry.Commands.Count > 0
                ? string.Join(", ", entry.Commands.Select(static c => c.Name))
                : "(none)";
            context.Output.WriteResultLine($"Commands       : {cmds}");

            if (!string.IsNullOrWhiteSpace(info.ManifestLoadError))
            {
                context.Output.WriteWarning($"Manifest warning: {info.ManifestLoadError}");
            }

            return Task.FromResult(ExitCodes.Success);
        }
        catch (Exception ex) when (ex is PluginOperationException or PluginRegistryException)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
