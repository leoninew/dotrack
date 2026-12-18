namespace Dotrack.Abstractions.Security;

/// <summary>
/// Exception thrown when persisting, loading, or deleting a secret via <see cref="ISecretStore"/> fails.
/// </summary>
public sealed class SecretStoreException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SecretStoreException"/> class.
    /// </summary>
    public SecretStoreException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SecretStoreException"/> class with a message.
    /// </summary>
    /// <param name="message">The error message explaining the secret store failure.</param>
    public SecretStoreException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SecretStoreException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The error message explaining the secret store failure.</param>
    /// <param name="innerException">The underlying exception that caused the failure.</param>
    public SecretStoreException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
