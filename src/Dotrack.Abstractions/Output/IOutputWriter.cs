namespace Dotrack.Abstractions.Output;

/// <summary>
/// Provides strictly separated channels for business result output (<c>stdout</c>)
/// and diagnostic, warning, or error output (<c>stderr</c>).
/// </summary>
public interface IOutputWriter
{
    /// <summary>
    /// Gets the active output format for the current command invocation.
    /// </summary>
    OutputFormat Format { get; }

    /// <summary>
    /// Gets the underlying standard output writer reserved exclusively for business results.
    /// </summary>
    TextWriter StandardOutput { get; }

    /// <summary>
    /// Gets the underlying standard error writer reserved for logs, diagnostics, warnings, and errors.
    /// </summary>
    TextWriter StandardError { get; }

    /// <summary>
    /// Writes business result text to <c>stdout</c> without appending a line terminator.
    /// </summary>
    /// <param name="text">The text to write.</param>
    void WriteResult(string text);

    /// <summary>
    /// Writes a line of business result text to <c>stdout</c>.
    /// </summary>
    /// <param name="text">The text line to write.</param>
    void WriteResultLine(string text = "");

    /// <summary>
    /// Serializes a business result payload as JSON and writes it to <c>stdout</c>.
    /// </summary>
    /// <typeparam name="T">The payload type.</typeparam>
    /// <param name="value">The value to serialize.</param>
    void WriteJson<T>(T value);

    /// <summary>
    /// Writes a diagnostic or progress message to <c>stderr</c>.
    /// </summary>
    /// <param name="message">The diagnostic message.</param>
    void WriteDiagnostic(string message);

    /// <summary>
    /// Writes a warning message to <c>stderr</c>.
    /// </summary>
    /// <param name="message">The warning message.</param>
    void WriteWarning(string message);

    /// <summary>
    /// Writes an error message to <c>stderr</c>.
    /// </summary>
    /// <param name="message">The error message.</param>
    void WriteError(string message);

    /// <summary>
    /// Flushes buffered output on both <see cref="StandardOutput"/> and <see cref="StandardError"/>.
    /// Recommended for long-running commands and before switching to raw binary streams.
    /// </summary>
    void Flush();
}
