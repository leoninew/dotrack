using DotRack.Abstractions.Host;
using DotRack.Abstractions.Output;
using DotRack.Abstractions.Security;
using Microsoft.Extensions.Configuration;

namespace DotRack.Abstractions.Commands;

/// <summary>
/// Provides runtime execution context, services, configuration, output channels, standard streams,
/// secret storage, and parsed option state for an executing DotRack command.
/// </summary>
public interface ICommandContext
{
    /// <summary>
    /// Gets the active output format requested for this command invocation.
    /// </summary>
    OutputFormat Format { get; }

    /// <summary>
    /// Gets the output writer separating business results (<c>stdout</c>) from diagnostics (<c>stderr</c>).
    /// </summary>
    IOutputWriter Output { get; }

    /// <summary>
    /// Gets the injectable standard input and raw binary standard streams for this invocation.
    /// </summary>
    ICommandStreams Streams { get; }

    /// <summary>
    /// Gets the scope-isolated cross-platform secret store available to commands and plugins.
    /// </summary>
    ISecretStore Secrets { get; }

    /// <summary>
    /// Gets the final dependency injection service provider built for this invocation.
    /// </summary>
    IServiceProvider Services { get; }

    /// <summary>
    /// Gets the merged layered configuration active for this invocation.
    /// </summary>
    IConfiguration Configuration { get; }

    /// <summary>
    /// Gets the host metadata describing branding, command identity, and API contract version.
    /// </summary>
    IHostMetadata Host { get; }

    /// <summary>
    /// Gets the resolved host directory paths.
    /// </summary>
    IHostPaths Paths { get; }

    /// <summary>
    /// Gets a value indicating whether verbose diagnostic output was enabled.
    /// </summary>
    bool IsVerbose { get; }

    /// <summary>
    /// Gets the active configuration profile name for this invocation.
    /// </summary>
    string ActiveProfile { get; }

    /// <summary>
    /// Gets any trailing unmatched command-line tokens captured when <see cref="CommandAttribute.AllowUnmatchedTokens"/> is enabled.
    /// </summary>
    IReadOnlyList<string> UnmatchedTokens { get; }

    /// <summary>
    /// Determines whether an option matching <paramref name="name"/> (primary name or alias)
    /// was explicitly provided on the command line.
    /// </summary>
    /// <param name="name">The option name or alias (for example, <c>"--output"</c> or <c>"-k"</c>).</param>
    /// <returns><see langword="true"/> if the option was explicitly specified; otherwise, <see langword="false"/>.</returns>
    bool HasOption(string name);

    /// <summary>
    /// Attempts to retrieve the parsed value of a command option by name or alias.
    /// </summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="name">The option name or alias.</param>
    /// <param name="value">When this method returns, contains the parsed value if found and compatible.</param>
    /// <returns><see langword="true"/> if the option value was retrieved; otherwise, <see langword="false"/>.</returns>
    bool TryGetOptionValue<T>(string name, out T? value);

    /// <summary>
    /// Attempts to retrieve the parsed value of a positional argument by name.
    /// </summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <param name="name">The positional argument name.</param>
    /// <param name="value">When this method returns, contains the parsed value if found and compatible.</param>
    /// <returns><see langword="true"/> if the argument value was retrieved; otherwise, <see langword="false"/>.</returns>
    bool TryGetArgumentValue<T>(string name, out T? value);
}
