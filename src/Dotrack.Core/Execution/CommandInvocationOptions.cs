using System.Text.Json;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Abstractions.Output;
using Dotrack.Abstractions.Security;
using Microsoft.Extensions.Configuration;

namespace Dotrack.Core.Execution;

/// <summary>
/// Execution parameters supplied to <see cref="CommandEngine"/> for a single CLI invocation.
/// </summary>
public sealed class CommandInvocationOptions
{
    /// <summary>
    /// Gets or sets the final dependency injection service provider built once by the host.
    /// </summary>
    public required IServiceProvider Services { get; init; }

    /// <summary>
    /// Gets or sets the merged layered configuration active for this invocation.
    /// </summary>
    public required IConfiguration Configuration { get; init; }

    /// <summary>
    /// Gets or sets the host metadata.
    /// </summary>
    public required IHostMetadata Host { get; init; }

    /// <summary>
    /// Gets or sets the resolved host directory paths.
    /// </summary>
    public required IHostPaths Paths { get; init; }

    /// <summary>
    /// Gets or sets the standard output writer reserved exclusively for business results and help text.
    /// </summary>
    public TextWriter StandardOutput { get; init; } = Console.Out;

    /// <summary>
    /// Gets or sets the standard error writer reserved for diagnostics, warnings, and errors.
    /// </summary>
    public TextWriter StandardError { get; init; } = Console.Error;

    /// <summary>
    /// Gets or sets an optional injectable <see cref="ICommandStreams"/> instance providing
    /// <c>stdin</c> and raw binary <c>stdin</c>/<c>stdout</c>/<c>stderr</c> streams.
    /// </summary>
    public ICommandStreams? Streams { get; init; }

    /// <summary>
    /// Gets or sets an optional injectable <see cref="ISecretStore"/> instance for scoped secret persistence.
    /// </summary>
    public ISecretStore? Secrets { get; init; }

    /// <summary>
    /// Gets or sets an optional environment variable resolver for test isolation.
    /// </summary>
    public Func<string, string?>? GetEnvironmentVariable { get; init; }

    /// <summary>
    /// Gets or sets the fallback output format resolved from configuration layers when not overridden on the command line.
    /// </summary>
    public OutputFormat DefaultOutputFormat { get; init; } = OutputFormat.Text;

    /// <summary>
    /// Gets or sets the fallback configuration profile name when not overridden on the command line.
    /// </summary>
    public string DefaultProfile { get; init; } = "default";

    /// <summary>
    /// Gets or sets a value indicating whether verbose diagnostics are enabled by default from configuration layers.
    /// </summary>
    public bool DefaultVerbose { get; init; }

    /// <summary>
    /// Gets or sets a value indicating whether host global options (<c>--output</c>, <c>--output-format</c>,
    /// <c>--profile</c>, <c>--verbose</c>, <c>--no-plugin</c>) are attached to the root command.
    /// </summary>
    public bool IncludeHostGlobalOptions { get; init; } = true;

    /// <summary>
    /// Gets or sets optional JSON serializer options used by <see cref="IOutputWriter.WriteJson{T}"/>.
    /// </summary>
    public JsonSerializerOptions? JsonSerializerOptions { get; init; }

    /// <summary>
    /// Gets or sets an optional handler invoked when the root <c>--version</c> option is passed.
    /// </summary>
    public Func<ICommandContext, CancellationToken, Task<int>>? VersionHandler { get; init; }
}
