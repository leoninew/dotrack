using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Core.Completion;

namespace Dotrack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>completion &lt;powershell|bash|zsh&gt;</c> command generating shell auto-completion scripts.
/// </summary>
[Command("completion", Description = "Generate shell auto-completion scripts (powershell, bash, zsh).")]
public sealed class CompletionCommand : CommandBase
{
    /// <summary>Gets or sets the target shell.</summary>
    [Argument(0, "shell", Description = "Target shell ('powershell', 'bash', or 'zsh').", Required = false)]
    public CompletionShell? Shell { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!Shell.HasValue)
        {
            throw new CommandUsageException(
                "Specify a target shell: 'powershell', 'bash', or 'zsh'.",
                "completion",
                "shell");
        }

        var script = CompletionScriptGenerator.Generate(Shell.Value, context.Host.CommandName);
        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Shell = Shell.Value.ToString().ToLowerInvariant(),
                context.Host.CommandName,
                Script = script,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        context.Output.WriteResultLine(script);
        return Task.FromResult(ExitCodes.Success);
    }
}
