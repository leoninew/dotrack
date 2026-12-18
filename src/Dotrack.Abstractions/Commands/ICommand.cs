namespace Dotrack.Abstractions.Commands;

/// <summary>
/// Represents an executable command in the Dotrack CLI platform.
/// </summary>
public interface ICommand
{
    /// <summary>
    /// Executes the command asynchronously and returns a standard process exit code.
    /// </summary>
    /// <param name="context">The execution context for the current invocation.</param>
    /// <param name="cancellationToken">A cancellation token triggered on user interruption or host shutdown.</param>
    /// <returns>The process exit code (see <see cref="ExitCodes"/>).</returns>
    Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default);
}
