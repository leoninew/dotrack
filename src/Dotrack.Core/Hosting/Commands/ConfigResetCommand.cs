using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Core.Configuration;

namespace Dotrack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config reset</c> subcommand clearing the target configuration layer atomically.
/// </summary>
[Command("reset", Description = "Reset configuration entries in the target layer.")]
public sealed class ConfigResetCommand(IConfigManager configManager) : CommandBase<ConfigCommand>
{
    /// <summary>Gets or sets a value indicating whether base <c>config.json</c> is reset instead of the active profile.</summary>
    [Option("--base", Description = "Reset base config.json instead of the active profile file.")]
    public bool UseBaseConfig { get; set; }

    /// <summary>Gets or sets a value indicating non-interactive confirmation.</summary>
    [Option("--yes", Description = "Confirm reset without interactive prompt.")]
    public bool Yes { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var activeProfile = configManager.Snapshot.ActiveProfile;
        var targetFile = configManager.Reset(activeProfile, UseBaseConfig);
        var scope = UseBaseConfig ? "BaseConfig" : $"Profile:{activeProfile}";

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Reset = true,
                Scope = scope,
                Profile = activeProfile,
                TargetFile = targetFile,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        context.Output.WriteResultLine($"Reset {scope} ({targetFile}).");
        return Task.FromResult(ExitCodes.Success);
    }
}
