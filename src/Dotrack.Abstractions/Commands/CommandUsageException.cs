namespace Dotrack.Abstractions.Commands;

/// <summary>
/// Represents a command usage or parameter validation failure that maps to <see cref="ExitCodes.UsageError"/>.
/// </summary>
public sealed class CommandUsageException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CommandUsageException"/> class.
    /// </summary>
    public CommandUsageException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandUsageException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The error message describing the usage violation.</param>
    public CommandUsageException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandUsageException"/> class with a specified error message
    /// and a reference to the inner exception that is the cause of this exception.
    /// </summary>
    /// <param name="message">The error message describing the usage violation.</param>
    /// <param name="innerException">The inner exception that caused this failure.</param>
    public CommandUsageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandUsageException"/> class with attribution metadata.
    /// </summary>
    /// <param name="message">The error message describing the usage violation.</param>
    /// <param name="commandName">The command name associated with the failure, if known.</param>
    /// <param name="memberName">The option, argument, or property name associated with the failure, if known.</param>
    /// <param name="innerException">The inner exception that caused this failure, if any.</param>
    public CommandUsageException(
        string message,
        string? commandName,
        string? memberName = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandName = commandName;
        MemberName = memberName;
    }

    /// <summary>
    /// Gets the command name associated with this usage error, if available.
    /// </summary>
    public string? CommandName { get; }

    /// <summary>
    /// Gets the option, argument, or property name associated with this usage error, if available.
    /// </summary>
    public string? MemberName { get; }
}
