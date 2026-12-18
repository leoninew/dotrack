using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Sources;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>source disable &lt;name&gt;</c> subcommand.
/// </summary>
[Command("disable", Description = "Disable a configured NuGet plugin source.")]
public sealed class SourceDisableCommand(PluginSourceStore sourceStore) : CommandBase<SourceCommand>
{
    /// <summary>Gets or sets the source name to disable.</summary>
    [Argument(0, "name", Description = "Name of the source to disable.", Required = true)]
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var updated = sourceStore.SetEnabled(context.Paths, Name, enabled: false);
            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new { updated.Name, updated.Url, updated.Enabled });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Disabled source '{updated.Name}'.");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (SourceOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
