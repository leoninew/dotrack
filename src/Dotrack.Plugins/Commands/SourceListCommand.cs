using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Plugins.Sources;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>source list</c> subcommand displaying configured sources without ever exposing secret values.
/// </summary>
[Command("list", Description = "List configured NuGet plugin sources.")]
public sealed class SourceListCommand(
    PluginSourceStore sourceStore,
    NuGetConfigSourceReader nuGetConfigReader,
    ISourceInputProvider inputProvider) : CommandBase<SourceCommand>
{
    /// <summary>Gets or sets an optional <c>nuget.config</c> file path to include in the listing.</summary>
    [Option("--nuget-config", Description = "Opt-in path to a standard nuget.config file.")]
    public string? NuGetConfigPath { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var combined = new List<PluginSourceEntry>(sourceStore.List(context.Paths));
            var nugetResult = nuGetConfigReader.LoadIfEnabled(
                context.Host,
                context.Configuration,
                NuGetConfigPath,
                inputProvider.GetEnvironmentVariable);

            if (nugetResult.IsEnabled)
            {
                var existingNames = new HashSet<string>(
                    combined.Select(static s => s.Name),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var nugetSource in nugetResult.Sources)
                {
                    if (existingNames.Add(nugetSource.Name))
                    {
                        combined.Add(nugetSource);
                    }
                }
            }

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new
                {
                    Count = combined.Count,
                    NuGetConfigEnabled = nugetResult.IsEnabled,
                    Sources = combined.Select(static s => new
                    {
                        s.Name,
                        s.Url,
                        s.Enabled,
                        s.ProtocolVersion,
                        s.AuthType,
                        s.Username,
                        s.SecretRef,
                        s.ApiKeyHeaderName,
                        Origin = s.IsFromNuGetConfig ? "nuget.config" : "sources.json",
                    }).ToArray(),
                });
                return Task.FromResult(ExitCodes.Success);
            }

            if (combined.Count == 0)
            {
                context.Output.WriteResultLine("No plugin sources configured.");
                return Task.FromResult(ExitCodes.Success);
            }

            foreach (var source in combined)
            {
                var status = source.Enabled ? "enabled" : "disabled";
                var origin = source.IsFromNuGetConfig ? " [nuget.config]" : string.Empty;
                var auth = source.AuthType == PluginSourceAuthType.None
                    ? "anonymous"
                    : $"{source.AuthType}{(source.SecretRef is not null ? $" ({source.SecretRef})" : string.Empty)}";

                context.Output.WriteResultLine($"{source.Name} [{status}] {source.Url} (v{source.ProtocolVersion}, auth: {auth}){origin}");
            }

            return Task.FromResult(ExitCodes.Success);
        }
        catch (SourceOperationException ex)
        {
            context.Output.WriteError(ex.Message);
            return Task.FromResult(ExitCodes.RuntimeError);
        }
    }
}
