using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Plugins.Installation;
using DotRack.Plugins.NuGet;
using DotRack.Plugins.Sources;

namespace DotRack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin install &lt;package-or-id&gt;</c> subcommand supporting both offline local <c>.nupkg</c>
/// archives and native <c>NuGet.Protocol</c> installation from configured public, private, or local directory sources.
/// </summary>
[Command("install", Description = "Install a DotRack plugin from a configured NuGet source or a local .nupkg file.")]
public sealed class PluginInstallCommand(
    RemotePluginManager remoteManager,
    ISourceInputProvider inputProvider) : CommandBase<PluginCommand>
{
    /// <summary>Gets or sets the NuGet package identifier or local <c>.nupkg</c> file path.</summary>
    [Argument(0, "package", Description = "NuGet package ID or path to a local .nupkg plugin package file.", Required = true)]
    public string Package { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional exact semantic version to install.</summary>
    [Option("--version", Description = "Exact semantic version to install (NuGet package ID mode).")]
    public string? Version { get; set; }

    /// <summary>Gets or sets a value indicating whether prerelease versions are included when resolving latest.</summary>
    [Option("--prerelease", Description = "Include prerelease versions when resolving the latest package.")]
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

        try
        {
            var (secret, provenance) = PluginCommandSecretHelper.ReadExplicitSecret(
                PasswordStdin,
                PasswordEnv,
                inputProvider,
                "plugin install");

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

            var result = await remoteManager
                .InstallAsync(
                    context.Paths,
                    context.Host,
                    context.Configuration,
                    context.Output.StandardError,
                    Package,
                    queryOptions,
                    Force,
                    inputProvider.GetEnvironmentVariable,
                    innerHttpMessageHandler: null,
                    cancellationToken)
                .ConfigureAwait(false);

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
                    result.Entry.Source,
                    result.Entry.InstallKind,
                    result.Entry.InstallPath,
                    result.Entry.Status,
                    result.Entry.Enabled,
                    result.WasUpgrade,
                    result.PreviousVersion,
                    Commands = result.Entry.Commands.Select(static c => c.Name).ToArray(),
                });
                return ExitCodes.Success;
            }

            var verb = result.WasUpgrade ? "Upgraded" : "Installed";
            var cmds = string.Join(", ", result.Entry.Commands.Select(static c => c.Name));
            context.Output.WriteResultLine($"{verb} plugin '{result.Entry.Id}' ({result.Entry.Version}).");
            if (!string.IsNullOrEmpty(result.Entry.Source))
            {
                context.Output.WriteResultLine($"Source   : {result.Entry.Source}");
            }

            if (!string.IsNullOrEmpty(cmds))
            {
                context.Output.WriteResultLine($"Commands : {cmds}");
            }

            context.Output.WriteResultLine($"Path     : {result.Entry.InstallPath}");
            return ExitCodes.Success;
        }
        catch (Exception ex) when (ex is PluginOperationException or SourceOperationException)
        {
            context.Output.WriteError(ex.Message);
            return ExitCodes.RuntimeError;
        }
    }
}
