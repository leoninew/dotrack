namespace DotRack.Abstractions.Commands;

/// <summary>
/// Declares the parent command type for a nested subcommand when not inheriting from <see cref="CommandBase{TParent}"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ParentCommandAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ParentCommandAttribute"/> class.
    /// </summary>
    /// <param name="parentCommandType">The parent command type.</param>
    public ParentCommandAttribute(Type parentCommandType)
    {
        ArgumentNullException.ThrowIfNull(parentCommandType);
        ParentCommandType = parentCommandType;
    }

    /// <summary>
    /// Gets the parent command type.
    /// </summary>
    public Type ParentCommandType { get; }
}
