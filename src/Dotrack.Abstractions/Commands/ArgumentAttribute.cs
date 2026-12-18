namespace Dotrack.Abstractions.Commands;

/// <summary>
/// Declares a positional command-line argument bound to a command property with an explicit zero-based order.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class ArgumentAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ArgumentAttribute"/> class with an explicit position order.
    /// </summary>
    /// <param name="order">The zero-based positional order of the argument.</param>
    public ArgumentAttribute(int order)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(order);
        Order = order;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ArgumentAttribute"/> class with an explicit position order and name.
    /// </summary>
    /// <param name="order">The zero-based positional order of the argument.</param>
    /// <param name="name">The display and binding name of the positional argument.</param>
    public ArgumentAttribute(int order, string name)
        : this(order)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    /// <summary>
    /// Gets the explicit zero-based positional order of the argument.
    /// </summary>
    public int Order { get; }

    /// <summary>
    /// Gets or sets the argument display and binding name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets a concise description shown in command help output.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the positional argument is required.
    /// </summary>
    public bool Required { get; set; }
}
