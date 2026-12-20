using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin uninstall &lt;id&gt;</c> subcommand safely removing installed or degraded plugins.
/// </summary>
[Command("uninstall", Description = "Uninstall a plugin and remove its registry and command index entries.")]
public sealed class PluginUninstallCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the plugin identifier to uninstall.</summary>
    [Argument(0, "id", Description = "The plugin identifier.", Required = true)]
    public string PluginId { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var result = manager.Uninstall(context.Paths, PluginId);
            foreach (var warning in result.Warnings)
            {
                context.Output.WriteWarning(warning);
            }

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    result.RemovedEntry.Id,
                    result.RemovedEntry.Version,
                    result.RemovedEntry.InstallKind,
                    Uninstalled = true,
                    result.DeletedInstallDirectory,
                    result.CleanedHistoricalDirectories,
                    result.CleanedCacheFiles,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Uninstalled plugin '{result.RemovedEntry.Id}' ({result.RemovedEntry.Version}).");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (Exception ex) when (ex is PluginOperationException or PluginRegistryException)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
