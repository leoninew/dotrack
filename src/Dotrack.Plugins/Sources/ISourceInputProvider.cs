namespace Dotrack.Plugins.Sources;

/// <summary>
/// Injectable input/environment boundary for <c>source</c> commands (<c>--password-stdin</c>, <c>--password-env</c>, and <c>nuget.config</c>).
/// </summary>
public interface ISourceInputProvider
{
    /// <summary>Gets the <see cref="TextReader"/> used when <c>--password-stdin</c> is specified.</summary>
    TextReader StandardInput { get; }

    /// <summary>Looks up an environment variable by name.</summary>
    string? GetEnvironmentVariable(string name);
}

/// <summary>
/// Default process-backed implementation of <see cref="ISourceInputProvider"/>.
/// </summary>
public sealed class ConsoleSourceInputProvider : ISourceInputProvider
{
    /// <summary>Gets a shared singleton instance.</summary>
    public static ConsoleSourceInputProvider Instance { get; } = new();

    /// <inheritdoc />
    public TextReader StandardInput => Console.In;

    /// <inheritdoc />
    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);
}
