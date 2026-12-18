namespace Dotrack.Abstractions.Output;

/// <summary>
/// Provides injectable access to standard input and raw binary standard streams
/// (<c>stdin</c>, <c>stdout</c>, and <c>stderr</c>) without static <see cref="Console"/> coupling.
/// </summary>
public interface ICommandStreams
{
    /// <summary>
    /// Gets the text reader for standard input (<c>stdin</c>).
    /// </summary>
    TextReader StandardInput { get; }

    /// <summary>
    /// Gets a value indicating whether standard input is redirected (for example, piped from another process).
    /// </summary>
    bool IsInputRedirected { get; }

    /// <summary>
    /// Gets a value indicating whether standard output is redirected.
    /// </summary>
    bool IsOutputRedirected { get; }

    /// <summary>
    /// Gets a value indicating whether standard error is redirected.
    /// </summary>
    bool IsErrorRedirected { get; }

    /// <summary>
    /// Opens the raw binary standard input stream (<c>stdin</c>).
    /// Callers should avoid interleaving reads between <see cref="StandardInput"/> and the returned stream.
    /// </summary>
    /// <returns>A readable stream backed by standard input.</returns>
    Stream OpenStandardInput();

    /// <summary>
    /// Opens the raw binary standard output stream (<c>stdout</c>).
    /// Callers should flush <see cref="IOutputWriter"/> before switching from text output to raw binary writes.
    /// </summary>
    /// <returns>A writable stream backed by standard output.</returns>
    Stream OpenStandardOutput();

    /// <summary>
    /// Opens the raw binary standard error stream (<c>stderr</c>).
    /// Callers should flush <see cref="IOutputWriter"/> before switching from text output to raw binary writes.
    /// </summary>
    /// <returns>A writable stream backed by standard error.</returns>
    Stream OpenStandardError();
}
