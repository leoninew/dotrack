namespace DotRack.Abstractions.Output;

/// <summary>
/// Specifies the output format requested for command business results written to <c>stdout</c>.
/// </summary>
public enum OutputFormat
{
    /// <summary>
    /// Human-readable plain text output.
    /// </summary>
    Text = 0,

    /// <summary>
    /// Machine-readable JSON output suitable for shell piping and automation.
    /// </summary>
    Json = 1,
}
