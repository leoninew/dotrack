using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Scaffolding;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin init &lt;name&gt;</c> subcommand scaffolding a dual-target (<c>net8.0;net10.0</c>) Dotrack plugin project.
/// </summary>
[Command("init", Description = "Scaffold a new dual-target Dotrack plugin project.")]
public sealed class PluginInitCommand(PluginScaffolder scaffolder) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the plugin project and package name.</summary>
    [Argument(0, "name", Description = "Plugin package and project name (for example, Acme.EchoPlugin).", Required = true)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the target project directory.</summary>
    [Option("--dir|--output-dir", Description = "Target directory for the scaffolded plugin project (defaults to ./<name>).")]
    public string? OutputDirectory { get; set; }

    /// <summary>Gets or sets the top-level CLI command name exposed by the plugin.</summary>
    [Option("--command", Description = "Top-level CLI command name exposed by the plugin.")]
    public string? CommandName { get; set; }

    /// <summary>Gets or sets the <c>Dotrack.Sdk</c> NuGet package version.</summary>
    [Option("--sdk-version", Description = "Dotrack.Sdk package version (defaults to the current Dotrack version).")]
    public string SdkVersion { get; set; } = PluginScaffoldOptions.DefaultSdkVersion;

    /// <summary>Gets or sets a value indicating whether existing files may be overwritten.</summary>
    [Option("--force", Description = "Overwrite existing files in the target directory.")]
    public bool Force { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var result = scaffolder.Scaffold(new PluginScaffoldOptions
            {
                Name = Name,
                OutputDirectory = OutputDirectory,
                CommandName = CommandName,
                SdkVersion = SdkVersion,
                Force = Force,
            });

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    result.ProjectName,
                    result.ProjectDirectory,
                    result.CommandName,
                    result.SdkVersion,
                    Files = result.GeneratedFiles,
                });
                return Task.FromResult(ExitCodes.Success);
            }

            context.Output.WriteResultLine($"Scaffolded Dotrack plugin '{result.ProjectName}' in '{result.ProjectDirectory}'.");
            context.Output.WriteResultLine($"Command : {result.CommandName}");
            context.Output.WriteResultLine($"SDK     : Dotrack.Sdk {result.SdkVersion}");
            foreach (var file in result.GeneratedFiles)
            {
                context.Output.WriteResultLine($"  + {Path.GetFileName(file)}");
            }

            return Task.FromResult(ExitCodes.Success);
        }
        catch (PluginOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
