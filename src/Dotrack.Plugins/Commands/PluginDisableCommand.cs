using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin disable &lt;id&gt;</c> subcommand.
/// </summary>
[Command("disable", Description = "Disable a plugin and remove its commands from the command index.")]
public sealed class PluginDisableCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the plugin identifier to disable.</summary>
    [Argument(0, "id", Description = "The plugin identifier.", Required = true)]
    public string PluginId { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var entry = manager.Disable(context.Paths, PluginId);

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

            context.Output.WriteResultLine($"Disabled plugin '{entry.Id}' ({entry.Version}).");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (Exception ex) when (ex is PluginOperationException or PluginRegistryException)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
