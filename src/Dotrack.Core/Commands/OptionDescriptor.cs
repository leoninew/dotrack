using System.Reflection;

namespace Dotrack.Core.Commands;

/// <summary>
/// Immutable metadata describing a registered command option.
/// </summary>
public sealed class OptionDescriptor
{
    internal OptionDescriptor(
        string name,
        IReadOnlyList<string> aliases,
        IReadOnlyList<string> allNames,
        Type valueType,
        bool isCollection,
        Type elementType,
        bool isSwitch,
        string? description,
        bool required,
        string? valueName,
        bool hidden,
        bool hasDefaultValue,
        object? defaultValue,
        PropertyInfo? property)
    {
        Name = name;
        Aliases = aliases;
        AllNames = allNames;
        ValueType = valueType;
        IsCollection = isCollection;
        ElementType = elementType;
        IsSwitch = isSwitch;
        Description = description;
        Required = required;
        ValueName = valueName;
        Hidden = hidden;
        HasDefaultValue = hasDefaultValue;
        DefaultValue = defaultValue;
        Property = property;
    }

    /// <summary>Gets the canonical primary option name (for example, <c>"--key"</c>).</summary>
    public string Name { get; }

    /// <summary>Gets secondary option names or short aliases (for example, <c>"-k"</c>, <c>"-pv"</c>).</summary>
    public IReadOnlyList<string> Aliases { get; }

    /// <summary>Gets all distinct names (primary followed by aliases) using case-sensitive comparison.</summary>
    public IReadOnlyList<string> AllNames { get; }

    /// <summary>Gets the target CLR type bound by this option.</summary>
    public Type ValueType { get; }

    /// <summary>Gets a value indicating whether this option binds a multi-value collection.</summary>
    public bool IsCollection { get; }

    /// <summary>Gets the scalar element type (same as <see cref="ValueType"/> for non-collections).</summary>
    public Type ElementType { get; }

    /// <summary>Gets a value indicating whether this option is a boolean switch (<see cref="bool"/> or <c>bool?</c>).</summary>
    public bool IsSwitch { get; }

    /// <summary>Gets the help description for this option.</summary>
    public string? Description { get; }

    /// <summary>Gets a value indicating whether this option is required.</summary>
    public bool Required { get; }

    /// <summary>Gets the optional placeholder name displayed in help text.</summary>
    public string? ValueName { get; }

    /// <summary>Gets a value indicating whether this option is hidden from help output.</summary>
    public bool Hidden { get; }

    /// <summary>Gets a value indicating whether an explicit default value was configured programmatically.</summary>
    public bool HasDefaultValue { get; }

    /// <summary>Gets the configured default value, if any.</summary>
    public object? DefaultValue { get; }

    /// <summary>Gets the bound property for declarative commands, or <see langword="null"/> for programmatic commands.</summary>
    public PropertyInfo? Property { get; }
}
