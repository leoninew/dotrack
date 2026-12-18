using System.Text.Json;
using Dotrack.Abstractions.Output;

namespace Dotrack.Core.Output;

/// <summary>
/// Renders machine-readable JSON business results exclusively to <c>stdout</c>,
/// guaranteeing that all diagnostics, warnings, and errors are isolated to <c>stderr</c>.
/// </summary>
public sealed class JsonOutputWriter : IOutputWriter
{
    private readonly JsonSerializerOptions _jsonOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonOutputWriter"/> class.
    /// </summary>
    /// <param name="standardOutput">The <c>stdout</c> writer reserved strictly for JSON business results.</param>
    /// <param name="standardError">The <c>stderr</c> writer reserved for diagnostics and errors.</param>
    /// <param name="jsonSerializerOptions">Optional JSON serializer options.</param>
    public JsonOutputWriter(
        TextWriter standardOutput,
        TextWriter standardError,
        JsonSerializerOptions? jsonSerializerOptions = null)
    {
        ArgumentNullException.ThrowIfNull(standardOutput);
        ArgumentNullException.ThrowIfNull(standardError);

        StandardOutput = standardOutput;
        StandardError = standardError;
        _jsonOptions = jsonSerializerOptions ?? OutputWriterFactory.DefaultJsonSerializerOptions;
    }

    /// <inheritdoc />
    public OutputFormat Format => OutputFormat.Json;

    /// <inheritdoc />
    public TextWriter StandardOutput { get; }

    /// <inheritdoc />
    public TextWriter StandardError { get; }

    /// <inheritdoc />
    public void WriteResult(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StandardOutput.Write(text);
    }

    /// <inheritdoc />
    public void WriteResultLine(string text = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        StandardOutput.WriteLine(text);
    }

    /// <inheritdoc />
    public void WriteJson<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, _jsonOptions);
        StandardOutput.WriteLine(json);
    }

    /// <inheritdoc />
    public void WriteDiagnostic(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        StandardError.WriteLine(message);
    }

    /// <inheritdoc />
    public void WriteWarning(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        StandardError.WriteLine(message);
    }

    /// <inheritdoc />
    public void WriteError(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        StandardError.WriteLine(message);
    }

    /// <inheritdoc />
    public void Flush()
    {
        StandardOutput.Flush();
        StandardError.Flush();
    }
}
