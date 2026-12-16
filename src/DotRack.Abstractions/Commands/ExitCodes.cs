namespace DotRack.Abstractions.Commands;

/// <summary>
/// Standard process exit codes defined by the DotRack CLI platform.
/// </summary>
public static class ExitCodes
{
    /// <summary>
    /// The command completed successfully.
    /// </summary>
    public const int Success = 0;

    /// <summary>
    /// The command failed due to an unexpected runtime error.
    /// </summary>
    public const int RuntimeError = 1;

    /// <summary>
    /// The command failed due to invalid command-line syntax, argument binding, or usage validation.
    /// </summary>
    public const int UsageError = 2;

    /// <summary>
    /// The command execution was cancelled (for example via <c>Ctrl+C</c>, <c>SIGINT</c>, or <c>SIGTERM</c>).
    /// </summary>
    public const int Cancelled = 130;
}
