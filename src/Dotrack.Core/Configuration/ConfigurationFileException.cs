namespace Dotrack.Core.Configuration;

/// <summary>
/// Exception thrown when a JSON configuration file is empty, malformed, or structurally invalid.
/// </summary>
public sealed class ConfigurationFileException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurationFileException"/> class.
    /// </summary>
    public ConfigurationFileException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurationFileException"/> class with a message.
    /// </summary>
    /// <param name="message">The error message.</param>
    public ConfigurationFileException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurationFileException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The underlying exception.</param>
    public ConfigurationFileException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurationFileException"/> class with file location metadata.
    /// </summary>
    /// <param name="filePath">The path to the invalid configuration file.</param>
    /// <param name="message">The diagnostic message.</param>
    /// <param name="innerException">The underlying parse exception, if any.</param>
    public ConfigurationFileException(string filePath, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }

    /// <summary>
    /// Gets the path of the configuration file that failed to load, if known.
    /// </summary>
    public string? FilePath { get; }
}
