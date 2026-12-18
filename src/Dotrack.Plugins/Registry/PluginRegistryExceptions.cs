namespace Dotrack.Plugins.Registry;

/// <summary>
/// Exception thrown when plugin registry persistence or parsing fails.
/// </summary>
public sealed class PluginRegistryException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PluginRegistryException"/> class.</summary>
    public PluginRegistryException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginRegistryException"/> class with a message.</summary>
    public PluginRegistryException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginRegistryException"/> class with a message and inner exception.</summary>
    public PluginRegistryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Exception thrown when a plugin's top-level command name or alias collides with a reserved host command
/// or with another enabled plugin's command.
/// </summary>
public sealed class PluginCommandConflictException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PluginCommandConflictException"/> class.</summary>
    public PluginCommandConflictException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginCommandConflictException"/> class with a message.</summary>
    public PluginCommandConflictException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginCommandConflictException"/> class with a message and inner exception.</summary>
    public PluginCommandConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginCommandConflictException"/> class with conflict metadata.</summary>
    public PluginCommandConflictException(
        string message,
        string pluginId,
        string conflictingToken,
        string existingOwner)
        : base(message)
    {
        PluginId = pluginId;
        ConflictingToken = conflictingToken;
        ExistingOwner = existingOwner;
    }

    /// <summary>Gets the plugin identifier being registered or enabled.</summary>
    public string? PluginId { get; }

    /// <summary>Gets the colliding command name or alias token.</summary>
    public string? ConflictingToken { get; }

    /// <summary>Gets the existing owner (<c>host</c> or another plugin identifier).</summary>
    public string? ExistingOwner { get; }
}
