using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Configuration;

namespace DotRack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config list</c> subcommand supporting text, JSON, <c>--show-source</c>, and <c>--format env</c>.
/// </summary>
[Command("list", Description = "List all effective configuration entries.")]
public sealed class ConfigListCommand(IConfigManager configManager) : CommandBase<ConfigCommand>
{
    /// <summary>Gets or sets a value indicating whether each entry's winning layer source is shown.</summary>
    [Option("--show-source", Description = "Display the layer that supplied each effective value.")]
    public bool ShowSource { get; set; }

    /// <summary>Gets or sets the text display layout (<c>table</c> or <c>env</c>).</summary>
    [Option("--format", Description = "Text display format ('table' or 'env').")]
    public string? DisplayFormat { get; set; }

    /// <summary>Gets or sets a value indicating whether sensitive values are revealed in plaintext.</summary>
    [Option("--reveal", Description = "Reveal plaintext values for sensitive configuration keys.")]
    public bool Reveal { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var isEnvFormat = false;
        if (!string.IsNullOrWhiteSpace(DisplayFormat))
        {
            var trimmed = DisplayFormat.Trim();
            if (string.Equals(trimmed, "env", StringComparison.OrdinalIgnoreCase))
            {
                isEnvFormat = true;
            }
            else if (!string.Equals(trimmed, "table", StringComparison.OrdinalIgnoreCase))
            {
                throw new CommandUsageException(
                    $"Invalid format '{DisplayFormat}'. Expected 'table' or 'env'.",
                    "config list",
                    "--format");
            }
        }

        var entries = configManager.Snapshot.GetOrderedEntries();
        var displayEntries = entries.Select(e =>
        {
            var displayValue = SensitiveConfigMasker.MaskIfSensitive(e.Key, e.Value, Reveal, out var masked);
            return new { e.Key, Value = displayValue, e.Source, Masked = masked };
        }).ToArray();

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                ActiveProfile = configManager.Snapshot.ActiveProfile,
                ActiveProfileSource = configManager.Snapshot.ActiveProfileSource,
                Entries = displayEntries,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        if (isEnvFormat)
        {
            foreach (var entry in displayEntries)
            {
                var envKey = ConfigKeyNormalizer.ToEnvironmentKey(entry.Key);
                context.Output.WriteResultLine($"{envKey}={entry.Value}");
            }

            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var entry in displayEntries)
        {
            context.Output.WriteResultLine(
                ShowSource
                    ? $"{entry.Key}={entry.Value} [{entry.Source}]"
                    : $"{entry.Key}={entry.Value}");
        }

        return Task.FromResult(ExitCodes.Success);
    }
}
