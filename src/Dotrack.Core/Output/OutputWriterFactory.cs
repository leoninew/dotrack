using System.Text.Json;
using System.Text.Json.Serialization;
using Dotrack.Abstractions.Output;

namespace Dotrack.Core.Output;

/// <summary>
/// Creates <see cref="IOutputWriter"/> instances configured with strict <c>stdout</c>/<c>stderr</c> separation.
/// </summary>
public static class OutputWriterFactory
{
    /// <summary>
    /// Gets the default JSON serializer options used for structured CLI output.
    /// </summary>
    public static JsonSerializerOptions DefaultJsonSerializerOptions { get; } = CreateDefaultJsonOptions();

    /// <summary>
    /// Creates an <see cref="IOutputWriter"/> for the specified <paramref name="format"/>.
    /// </summary>
    /// <param name="format">The active output format.</param>
    /// <param name="standardOutput">The stream writer reserved for business result output.</param>
    /// <param name="standardError">The stream writer reserved for diagnostics, warnings, and errors.</param>
    /// <param name="jsonSerializerOptions">Optional custom JSON serializer options.</param>
    /// <returns>A configured <see cref="IOutputWriter"/>.</returns>
    public static IOutputWriter Create(
        OutputFormat format,
        TextWriter standardOutput,
        TextWriter standardError,
        JsonSerializerOptions? jsonSerializerOptions = null)
    {
        ArgumentNullException.ThrowIfNull(standardOutput);
        ArgumentNullException.ThrowIfNull(standardError);

        return format switch
        {
            OutputFormat.Json => new JsonOutputWriter(standardOutput, standardError, jsonSerializerOptions),
            OutputFormat.Text => new TextOutputWriter(standardOutput, standardError, jsonSerializerOptions),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported output format."),
        };
    }

    private static JsonSerializerOptions CreateDefaultJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
