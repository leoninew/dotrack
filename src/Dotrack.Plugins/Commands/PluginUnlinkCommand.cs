using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin unlink &lt;id&gt;</c> subcommand detaching a linked development plugin without deleting local files.
/// </summary>
[Command("unlink", Description = "Detach a linked local plugin without deleting its build directory.")]
public sealed class PluginUnlinkCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the plugin identifier to unlink.</summary>
    [Argument(0, "id", Description = "The linked plugin identifier.", Required = true)]
    public string PluginId { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var removed = manager.Unlink(context.Paths, PluginId);

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    removed.Id,
                    removed.Version,
                    removed.InstallPath,
                    Unlinked = true,
                    DeletedDirectory = false,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Unlinked plugin '{removed.Id}' (local directory preserved: {removed.InstallPath}).");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (Exception ex) when (ex is PluginOperationException or PluginRegistryException)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
