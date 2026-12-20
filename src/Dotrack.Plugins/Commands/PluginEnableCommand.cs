using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin enable &lt;id&gt;</c> subcommand.
/// </summary>
[Command("enable", Description = "Enable a disabled or degraded plugin and refresh the command index.")]
public sealed class PluginEnableCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the plugin identifier to enable.</summary>
    [Argument(0, "id", Description = "The plugin identifier.", Required = true)]
    public string PluginId { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var entry = manager.Enable(context.Paths, PluginId);

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    entry.Id,
                    entry.Version,
                    entry.Enabled,
                    entry.Status,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Enabled plugin '{entry.Id}' ({entry.Version}).");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (Exception ex) when (ex is PluginOperationException or PluginRegistryException)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
