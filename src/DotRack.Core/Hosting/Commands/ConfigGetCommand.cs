using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Configuration;

namespace DotRack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config get &lt;key&gt;</c> subcommand.
/// </summary>
[Command("get", Description = "Get the effective value of a configuration key.")]
public sealed class ConfigGetCommand(IConfigManager configManager) : CommandBase<ConfigCommand>
{
    /// <summary>Gets or sets the configuration key to look up.</summary>
    [Argument(0, "key", Description = "Configuration key (supports ':' or '__' separators).", Required = true)]
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the winning layer source is displayed.</summary>
    [Option("--show-source", Description = "Show the configuration layer that provided this value.")]
    public bool ShowSource { get; set; }

    /// <summary>Gets or sets a value indicating whether sensitive values are revealed in plaintext.</summary>
    [Option("--reveal", Description = "Reveal plaintext value for sensitive configuration keys.")]
    public bool Reveal { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var normalizedKey = ConfigKeyNormalizer.NormalizeKey(Key);
        if (!configManager.Snapshot.TryGet(normalizedKey, out var entry) || entry is null)
        {
            context.Output.WriteError($"Configuration key '{normalizedKey}' is not set.");
            return Task.FromResult(ExitCodes.RuntimeError);
        }

        var displayValue = SensitiveConfigMasker.MaskIfSensitive(entry.Key, entry.Value, Reveal, out var masked);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                entry.Key,
                Value = displayValue,
                entry.Source,
                ActiveProfile = configManager.Snapshot.ActiveProfile,
                Masked = masked,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        context.Output.WriteResultLine(ShowSource ? $"{displayValue} ({entry.Source})" : displayValue);
        return Task.FromResult(ExitCodes.Success);
    }
}
