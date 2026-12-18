using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin link &lt;directory&gt;</c> subcommand linking a local build output directory for development debugging.
/// </summary>
[Command("link", Description = "Link a local plugin build output directory for development debugging.")]
public sealed class PluginLinkCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the local build output directory containing <c>dotrack-plugin.json</c>.</summary>
    [Argument(0, "directory", Description = "Path to a built plugin output directory containing dotrack-plugin.json.", Required = true)]
    public string DirectoryPath { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether incompatible host API checks are bypassed with a warning.</summary>
    [Option("--force", Description = "Bypass hostApiVersion compatibility check with a warning.")]
    public bool Force { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var result = manager.LinkDirectory(context.Paths, context.Host, DirectoryPath, Force);
            foreach (var warning in result.Warnings)
            {
                context.Output.WriteWarning(warning);
            }

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    result.Entry.Id,
                    result.Entry.Version,
                    result.Entry.InstallKind,
                    result.Entry.InstallPath,
                    result.Entry.Status,
                    result.Entry.Enabled,
                    Commands = result.Entry.Commands.Select(static c => c.Name).ToArray(),
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Linked plugin '{result.Entry.Id}' ({result.Entry.Version}) -> {result.Entry.InstallPath}");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (PluginOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
