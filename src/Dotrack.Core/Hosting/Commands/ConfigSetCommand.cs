using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Core.Configuration;

namespace Dotrack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config set</c> subcommand supporting both <c>config set &lt;key&gt; &lt;value&gt;</c>
/// and batch <c>config set k1=v1 [k2=v2 ...]</c>.
/// </summary>
[Command("set", Description = "Set one or more configuration values.")]
public sealed class ConfigSetCommand(IConfigManager configManager) : CommandBase<ConfigCommand>
{
    /// <summary>Gets or sets a value indicating whether writes target base <c>config.json</c> instead of the active profile.</summary>
    [Option("--base", Description = "Write to base config.json instead of the active profile file.")]
    public bool UseBaseConfig { get; set; }

    /// <summary>Gets or sets the positional arguments (<c>&lt;key&gt; &lt;value&gt;</c> or <c>k=v ...</c>).</summary>
    [Argument(0, "entries", Description = "Either '<key> <value>' or one or more '<key>=<value>' pairs.", Required = true)]
    public string[] Entries { get; set; } = [];

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var updates = ParseUpdates(Entries);
        var activeProfile = configManager.Snapshot.ActiveProfile;
        var targetFile = configManager.Set(activeProfile, UseBaseConfig, updates);
        var scope = UseBaseConfig ? "BaseConfig" : $"Profile:{activeProfile}";

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Scope = scope,
                Profile = activeProfile,
                TargetFile = targetFile,
                Updated = updates,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var (key, value) in updates)
        {
            context.Output.WriteResultLine($"{key}={value} ({scope})");
        }

        return Task.FromResult(ExitCodes.Success);
    }

    private static Dictionary<string, string> ParseUpdates(string[] entries)
    {
        if (entries.Length == 0)
        {
            throw new CommandUsageException(
                "Expected '<key> <value>' or one or more '<key>=<value>' assignments.",
                "config set",
                "entries");
        }

        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Mode 1: config set <key> <value> (exactly 2 tokens and first token does not contain '=')
        if (entries.Length == 2 && !entries[0].Contains('=', StringComparison.Ordinal))
        {
            var key = ConfigKeyNormalizer.NormalizeKey(entries[0]);
            updates[key] = entries[1];
            return updates;
        }

        // Mode 2: config set k1=v1 [k2=v2 ...]
        foreach (var token in entries)
        {
            var equalsIndex = token.IndexOf('=', StringComparison.Ordinal);
            if (equalsIndex <= 0)
            {
                throw new CommandUsageException(
                    $"Invalid assignment '{token}'. Use '<key> <value>' or '<key>=<value>'.",
                    "config set",
                    "entries");
            }

            var rawKey = token[..equalsIndex];
            var value = token[(equalsIndex + 1)..];
            var normalizedKey = ConfigKeyNormalizer.NormalizeKey(rawKey);
            updates[normalizedKey] = value;
        }

        return updates;
    }
}
