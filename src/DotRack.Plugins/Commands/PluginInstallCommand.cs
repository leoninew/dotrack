using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Plugins.Installation;

namespace DotRack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin install &lt;nupkgPath&gt;</c> subcommand for offline transactional installation.
/// </summary>
[Command("install", Description = "Install a DotRack plugin from a local .nupkg package file.")]
public sealed class PluginInstallCommand(LocalPluginManager manager) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the local <c>.nupkg</c> package file path.</summary>
    [Argument(0, "package", Description = "Path to a local .nupkg plugin package file.", Required = true)]
    public string PackagePath { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether incompatible host API checks are bypassed with a warning.</summary>
    [Option("--force", Description = "Bypass hostApiVersion compatibility check with a warning.")]
    public bool Force { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var result = manager.InstallFromPackage(context.Paths, context.Host, PackagePath, Force);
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
                    result.WasUpgrade,
                    result.PreviousVersion,
                    Commands = result.Entry.Commands.Select(static c => c.Name).ToArray(),
                });
                return Task.FromResult(ExitCodes.Success);
            }

            var verb = result.WasUpgrade ? "Upgraded" : "Installed";
            var cmds = string.Join(", ", result.Entry.Commands.Select(static c => c.Name));
            context.Output.WriteResultLine($"{verb} plugin '{result.Entry.Id}' ({result.Entry.Version}).");
            if (!string.IsNullOrEmpty(cmds))
            {
                context.Output.WriteResultLine($"Commands : {cmds}");
            }

            context.Output.WriteResultLine($"Path     : {result.Entry.InstallPath}");
            return Task.FromResult(ExitCodes.Success);
        }
        catch (PluginOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
