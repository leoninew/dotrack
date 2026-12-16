using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Plugins.Installation;
using DotRack.Plugins.NuGet;
using DotRack.Plugins.Sources;

namespace DotRack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin upgrade [&lt;id&gt;] [--all]</c> subcommand upgrading installed plugins via <c>NuGet.Protocol</c>
/// with atomic replacement and automatic rollback on failure.
/// </summary>
[Command("upgrade", Description = "Upgrade one or all installed plugins from configured NuGet sources.")]
public sealed class PluginUpgradeCommand(
    RemotePluginManager remoteManager,
    ISourceInputProvider inputProvider) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the optional plugin identifier to upgrade (omit when using <c>--all</c>).</summary>
    [Argument(0, "id", Description = "Plugin identifier to upgrade (omit when using --all).", Required = false)]
    public string? PluginId { get; set; }

    /// <summary>Gets or sets a value indicating whether all installed non-linked plugins should be upgraded.</summary>
    [Option("--all", Description = "Upgrade all installed plugins (skipping locally linked plugins).")]
    public bool All { get; set; }

    /// <summary>Gets or sets an optional exact target version (single-plugin upgrade only).</summary>
    [Option("--version", Description = "Exact target semantic version to upgrade to (cannot be combined with --all).")]
    public string? Version { get; set; }

    /// <summary>Gets or sets a value indicating whether prerelease versions are included.</summary>
    [Option("--prerelease", Description = "Include prerelease versions when checking for upgrades.")]
    public bool Prerelease { get; set; }

    /// <summary>Gets or sets a specific configured source name, feed URL, or local directory path.</summary>
    [Option("--source", Description = "Configured source name, NuGet feed URL, or local directory path.")]
    public string? Source { get; set; }

    /// <summary>Gets or sets a value indicating whether NuGet HTTP and local caches should be bypassed.</summary>
    [Option("--no-cache", Description = "Bypass NuGet HTTP and local caches to query fresh versions directly.")]
    public bool NoCache { get; set; }

    /// <summary>Gets or sets an opt-in <c>nuget.config</c> file path.</summary>
    [Option("--nuget-config", Description = "Opt-in path to a standard nuget.config file.")]
    public string? NuGetConfigPath { get; set; }

    /// <summary>Gets or sets a value indicating whether to read a one-shot source secret from standard input.</summary>
    [Option("--password-stdin", Description = "Read a one-shot source password/token/API key from stdin.")]
    public bool PasswordStdin { get; set; }

    /// <summary>Gets or sets an environment variable name containing a one-shot source secret.</summary>
    [Option("--password-env", Description = "Read a one-shot source secret from an environment variable.")]
    public string? PasswordEnv { get; set; }

    /// <summary>Gets or sets a value indicating whether interactive credential prompts are enabled.</summary>
    [Option("--interactive", Description = "Allow interactive NuGet credential prompts (disabled by default).")]
    public bool Interactive { get; set; }

    /// <summary>Gets or sets a value indicating whether incompatible host API checks are bypassed with a warning.</summary>
    [Option("--force", Description = "Bypass hostApiVersion compatibility check with a warning.")]
    public bool Force { get; set; }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var hasId = !string.IsNullOrWhiteSpace(PluginId);
        if (!hasId && !All)
        {
            throw new CommandUsageException(
                "Specify a plugin ID to upgrade or pass '--all'.",
                "plugin upgrade",
                "id");
        }

        if (hasId && All)
        {
            throw new CommandUsageException(
                "Cannot specify both a plugin ID and '--all'.",
                "plugin upgrade",
                "--all");
        }

        if (All && !string.IsNullOrWhiteSpace(Version))
        {
            throw new CommandUsageException(
                "Cannot combine '--version' with '--all'.",
                "plugin upgrade",
                "--version");
        }

        try
        {
            var (secret, provenance) = PluginCommandSecretHelper.ReadExplicitSecret(
                PasswordStdin,
                PasswordEnv,
                inputProvider,
                "plugin upgrade");

            var queryOptions = new NuGetPluginQueryOptions
            {
                Source = Source,
                Version = Version,
                IncludePrerelease = Prerelease,
                NoCache = NoCache,
                NuGetConfigPath = NuGetConfigPath,
                ExplicitSecret = secret,
                ExplicitSecretProvenance = provenance,
                Interactive = Interactive,
            };

            var batch = await remoteManager
                .UpgradeAsync(
                    context.Paths,
                    context.Host,
                    context.Configuration,
                    context.Output.StandardError,
                    PluginId,
                    All,
                    queryOptions,
                    Force,
                    inputProvider.GetEnvironmentVariable,
                    innerHttpMessageHandler: null,
                    cancellationToken)
                .ConfigureAwait(false);

            foreach (var item in batch.Items)
            {
                foreach (var warning in item.Warnings)
                {
                    context.Output.WriteWarning(warning);
                }
            }

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    Count = batch.Items.Count,
                    HasFailures = batch.HasFailures,
                    Results = batch.Items.Select(static i => new
                    {
                        i.PluginId,
                        Status = FormatStatusName(i.Status),
                        i.PreviousVersion,
                        i.NewVersion,
                        i.SourceName,
                        i.ErrorMessage,
                    }).ToArray(),
                });

                return batch.HasFailures ? ExitCodes.RuntimeError : ExitCodes.Success;
            }

            if (batch.Items.Count == 0)
            {
                context.Output.WriteResultLine("No plugins installed.");
                return ExitCodes.Success;
            }

            foreach (var item in batch.Items)
            {
                switch (item.Status)
                {
                    case PluginUpgradeStatus.Upgraded:
                        context.Output.WriteResultLine(
                            $"Upgraded plugin '{item.PluginId}' from {item.PreviousVersion} to {item.NewVersion} (source: {item.SourceName}).");
                        break;
                    case PluginUpgradeStatus.UpToDate:
                        context.Output.WriteResultLine(
                            $"Plugin '{item.PluginId}' ({item.PreviousVersion}) is already up-to-date.");
                        break;
                    case PluginUpgradeStatus.SkippedLinked:
                        context.Output.WriteResultLine(
                            $"Skipped linked plugin '{item.PluginId}' ({item.PreviousVersion}).");
                        break;
                    case PluginUpgradeStatus.Failed:
                        context.Output.WriteError(
                            $"Failed to upgrade plugin '{item.PluginId}' (kept {item.PreviousVersion}): {item.ErrorMessage}");
                        break;
                }
            }

            return batch.HasFailures ? ExitCodes.RuntimeError : ExitCodes.Success;
        }
        catch (Exception ex) when (ex is PluginOperationException or SourceOperationException)
        {
            context.Output.WriteError(ex.Message);
            return ExitCodes.RuntimeError;
        }
    }

    private static string FormatStatusName(PluginUpgradeStatus status) => status switch
    {
        PluginUpgradeStatus.Upgraded => "upgraded",
        PluginUpgradeStatus.UpToDate => "up-to-date",
        PluginUpgradeStatus.SkippedLinked => "skipped-linked",
        PluginUpgradeStatus.Failed => "failed",
        _ => status.ToString(),
    };
}
