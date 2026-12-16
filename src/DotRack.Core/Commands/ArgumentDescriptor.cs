using System.Reflection;

namespace DotRack.Core.Commands;

/// <summary>
/// Immutable metadata describing a registered positional command argument.
/// </summary>
public sealed class ArgumentDescriptor
{
    internal ArgumentDescriptor(
        int order,
        string name,
        Type valueType,
        bool isCollection,
        Type elementType,
        string? description,
        bool required,
        bool hasDefaultValue,
        object? defaultValue,
        PropertyInfo? property)
    {
        Order = order;
        Name = name;
        ValueType = valueType;
        IsCollection = isCollection;
        ElementType = elementType;
        Description = description;
        Required = required;
        HasDefaultValue = hasDefaultValue;
        DefaultValue = defaultValue;
        Property = property;
    }

    /// <summary>Gets the explicit zero-based positional order of this argument.</summary>
    public int Order { get; }

    /// <summary>Gets the argument display and lookup name.</summary>
    public string Name { get; }

    /// <summary>Gets the target CLR type bound by this argument.</summary>
    public Type ValueType { get; }

    /// <summary>Gets a value indicating whether this argument binds a trailing multi-value collection.</summary>
    public bool IsCollection { get; }

    /// <summary>Gets the scalar element type (same as <see cref="ValueType"/> for non-collections).</summary>
    public Type ElementType { get; }

    /// <summary>Gets the help description for this argument.</summary>
    public string? Description { get; }

    /// <summary>Gets a value indicating whether this argument is required.</summary>
    public bool Required { get; }

    /// <summary>Gets a value indicating whether an explicit default value was configured programmatically.</summary>
    public bool HasDefaultValue { get; }

    /// <summary>Gets the configured default value, if any.</summary>
    public object? DefaultValue { get; }

    /// <summary>Gets the bound property for declarative commands, or <see langword="null"/> for programmatic commands.</summary>
    public PropertyInfo? Property { get; }
}
