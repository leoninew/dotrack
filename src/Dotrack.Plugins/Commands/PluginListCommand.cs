using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin list</c> subcommand displaying all installed and linked plugins and their health status.
/// </summary>
[Command("list", Description = "List all registered Dotrack plugins and their status.")]
public sealed class PluginListCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var plugins = manager.List(context.Paths);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Count = plugins.Count,
                Plugins = plugins.Select(static p => new
                {
                    p.Id,
                    p.Version,
                    p.InstallKind,
                    p.Enabled,
                    p.Status,
                    p.DegradedReason,
                    p.ShadowNotice,
                    Commands = p.Commands.Select(static c => c.Name).ToArray(),
                }).ToArray(),
            });
            return Task.FromResult(ExitCodes.Success);
        }

        if (plugins.Count == 0)
        {
            context.Output.WriteResultLine("No plugins installed.");
            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var plugin in plugins)
        {
            var state = plugin.Status == PluginStatus.Degraded
                ? "degraded"
                : !plugin.Enabled
                    ? "disabled"
                    : plugin.InstallKind == PluginInstallKind.Linked
                        ? "linked"
                        : plugin.InstallKind == PluginInstallKind.Bundled
                            ? "bundled"
                            : "enabled";
            var commands = plugin.Commands.Count > 0
                ? string.Join(", ", plugin.Commands.Select(static c => c.Name))
                : "(none)";

            var line = $"{plugin.Id} {plugin.Version} [{state}] commands: {commands}";
            if (!string.IsNullOrWhiteSpace(plugin.ShadowNotice))
            {
                line += $" ({plugin.ShadowNotice})";
            }

            if (!string.IsNullOrWhiteSpace(plugin.DegradedReason))
            {
                line += $" ({plugin.DegradedReason})";
            }

            context.Output.WriteResultLine(line);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}
