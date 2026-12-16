using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Configuration;

namespace DotRack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config unset &lt;key&gt;</c> subcommand.
/// </summary>
[Command("unset", Description = "Remove a configuration key from the target layer.")]
public sealed class ConfigUnsetCommand(IConfigManager configManager) : CommandBase<ConfigCommand>
{
    /// <summary>Gets or sets a value indicating whether removal targets base <c>config.json</c> instead of the active profile.</summary>
    [Option("--base", Description = "Remove from base config.json instead of the active profile file.")]
    public bool UseBaseConfig { get; set; }

    /// <summary>Gets or sets the configuration key to remove.</summary>
    [Argument(0, "key", Description = "Configuration key to remove.", Required = true)]
    public string Key { get; set; } = string.Empty;

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var normalizedKey = ConfigKeyNormalizer.NormalizeKey(Key);
        var activeProfile = configManager.Snapshot.ActiveProfile;
        var removed = configManager.Unset(activeProfile, UseBaseConfig, normalizedKey, out var targetFile);
        var scope = UseBaseConfig ? "BaseConfig" : $"Profile:{activeProfile}";

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Key = normalizedKey,
                Removed = removed,
                Scope = scope,
                Profile = activeProfile,
                TargetFile = targetFile,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        context.Output.WriteResultLine(
            removed
                ? $"Removed '{normalizedKey}' from {scope}."
                : $"Key '{normalizedKey}' was not set in {scope}.");
        return Task.FromResult(ExitCodes.Success);
    }
}
