using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Sources;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>source remove &lt;name&gt;</c> subcommand.
/// </summary>
[Command("remove", Description = "Remove a configured NuGet plugin source and any stored credentials for it.")]
public sealed class SourceRemoveCommand(
    PluginSourceStore sourceStore,
    ICredentialStore credentialStore) : CommandBase<SourceCommand>
{
    /// <summary>Gets or sets the source name to remove.</summary>
    [Argument(0, "name", Description = "Name of the source to remove.", Required = true)]
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var removed = sourceStore.Remove(context.Paths, Name);
            var credentialRemoved = credentialStore.Remove(context.Paths, removed.Name);

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    removed.Name,
                    removed.Url,
                    Removed = true,
                    CredentialRemoved = credentialRemoved,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Removed source '{removed.Name}'.");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (SourceOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
