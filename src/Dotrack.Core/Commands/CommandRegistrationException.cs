namespace Dotrack.Core.Commands;

/// <summary>
/// Exception thrown during command registration when the command model contains conflicts or invalid definitions.
/// </summary>
public sealed class CommandRegistrationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CommandRegistrationException"/> class.
    /// </summary>
    public CommandRegistrationException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandRegistrationException"/> class with an error message.
    /// </summary>
    /// <param name="message">The diagnostic message.</param>
    public CommandRegistrationException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandRegistrationException"/> class with an error message and inner exception.
    /// </summary>
    /// <param name="message">The diagnostic message.</param>
    /// <param name="innerException">The underlying exception.</param>
    public CommandRegistrationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandRegistrationException"/> class with diagnostic location metadata.
    /// </summary>
    /// <param name="message">The diagnostic message.</param>
    /// <param name="commandPath">The command path where registration failed, if known.</param>
    /// <param name="conflictSymbol">The conflicting command, option, or argument token, if known.</param>
    public CommandRegistrationException(string message, string? commandPath, string? conflictSymbol = null)
        : base(message)
    {
        CommandPath = commandPath;
        ConflictSymbol = conflictSymbol;
    }

    /// <summary>
    /// Gets the command path associated with this registration error, if known.
    /// </summary>
    public string? CommandPath { get; }

    /// <summary>
    /// Gets the conflicting symbol token associated with this registration error, if known.
    /// </summary>
    public string? ConflictSymbol { get; }
}
