using DotRack.Abstractions.Output;

namespace DotRack.Core.Output;

/// <summary>
/// Default <see cref="ICommandStreams"/> backed by the live OS process standard streams.
/// </summary>
public sealed class ConsoleCommandStreams : ICommandStreams
{
    /// <summary>
    /// Gets the shared singleton instance backed by process <see cref="Console"/> streams.
    /// </summary>
    public static ConsoleCommandStreams Instance { get; } = new();

    private ConsoleCommandStreams()
    {
    }

    /// <inheritdoc />
    public TextReader StandardInput => Console.In;

    /// <inheritdoc />
    public bool IsInputRedirected => Console.IsInputRedirected;

    /// <inheritdoc />
    public bool IsOutputRedirected => Console.IsOutputRedirected;

    /// <inheritdoc />
    public bool IsErrorRedirected => Console.IsErrorRedirected;

    /// <inheritdoc />
    public Stream OpenStandardInput() => Console.OpenStandardInput();

    /// <inheritdoc />
    public Stream OpenStandardOutput() => Console.OpenStandardOutput();

    /// <inheritdoc />
    public Stream OpenStandardError() => Console.OpenStandardError();
}
