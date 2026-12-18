using System.Globalization;

namespace Dotrack.Abstractions.Host;

/// <summary>
/// Represents the host-to-plugin API contract version (<c>Major.Minor</c>) and evaluates compatibility.
/// </summary>
public readonly record struct HostApiVersion : IComparable<HostApiVersion>
{
    /// <summary>
    /// The string representation of the current Dotrack host API version.
    /// </summary>
    public const string CurrentVersionString = "0.2";

    /// <summary>
    /// Gets the current Dotrack host API version (<c>0.2</c>).
    /// </summary>
    public static HostApiVersion Current { get; } = new(0, 2);

    /// <summary>
    /// Initializes a new instance of the <see cref="HostApiVersion"/> struct.
    /// </summary>
    /// <param name="major">The non-negative major version component.</param>
    /// <param name="minor">The non-negative minor version component.</param>
    public HostApiVersion(int major, int minor)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(major);
        ArgumentOutOfRangeException.ThrowIfNegative(minor);

        Major = major;
        Minor = minor;
    }

    /// <summary>
    /// Gets the major version component.
    /// </summary>
    public int Major { get; }

    /// <summary>
    /// Gets the minor version component.
    /// </summary>
    public int Minor { get; }

    /// <summary>
    /// Parses a <c>Major.Minor</c> host API version string.
    /// </summary>
    /// <param name="value">The version string to parse.</param>
    /// <returns>The parsed <see cref="HostApiVersion"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is null or whitespace.</exception>
    /// <exception cref="FormatException">Thrown when <paramref name="value"/> is not a valid <c>Major.Minor</c> version.</exception>
    public static HostApiVersion Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        if (!TryParse(value, out var parsed))
        {
            throw new FormatException(
                $"Invalid host API version '{value}'. Expected 'Major.Minor' with non-negative integers.");
        }

        return parsed;
    }

    /// <summary>
    /// Attempts to parse a <c>Major.Minor</c> host API version string.
    /// </summary>
    /// <param name="value">The version string to parse.</param>
    /// <param name="result">When this method returns, contains the parsed version if parsing succeeded.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> was parsed successfully; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(string? value, out HostApiVersion result)
    {
        result = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        var dotIndex = trimmed.IndexOf('.', StringComparison.Ordinal);
        if (dotIndex <= 0 || dotIndex != trimmed.LastIndexOf('.'))
        {
            return false;
        }

        var majorSpan = trimmed.AsSpan(0, dotIndex);
        var minorSpan = trimmed.AsSpan(dotIndex + 1);

        if (!int.TryParse(majorSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(minorSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        result = new HostApiVersion(major, minor);
        return true;
    }

    /// <summary>
    /// Determines whether a host running <paramref name="hostVersion"/> can load a plugin targeting
    /// <paramref name="pluginRequiredVersion"/>.
    /// </summary>
    /// <param name="hostVersion">The host's supported API version.</param>
    /// <param name="pluginRequiredVersion">The API version declared by the plugin.</param>
    /// <returns><see langword="true"/> if the versions are compatible; otherwise, <see langword="false"/>.</returns>
    public static bool IsCompatible(HostApiVersion hostVersion, HostApiVersion pluginRequiredVersion)
    {
        return hostVersion.IsCompatibleWith(pluginRequiredVersion);
    }

    /// <summary>
    /// Determines whether this host API version is compatible with the API version required by a plugin.
    /// During <c>0.x</c> incubation, <c>Major.Minor</c> must match strictly; from <c>1.0</c> onward,
    /// <c>Major</c> must match and the host version must be greater than or equal to the plugin's required version.
    /// </summary>
    /// <param name="requiredByPlugin">The API version declared by the plugin.</param>
    /// <returns><see langword="true"/> if compatible; otherwise, <see langword="false"/>.</returns>
    public bool IsCompatibleWith(HostApiVersion requiredByPlugin)
    {
        if (Major == 0 || requiredByPlugin.Major == 0)
        {
            return Major == requiredByPlugin.Major && Minor == requiredByPlugin.Minor;
        }

        return Major == requiredByPlugin.Major && Minor >= requiredByPlugin.Minor;
    }

    /// <inheritdoc />
    public int CompareTo(HostApiVersion other)
    {
        var majorComparison = Major.CompareTo(other.Major);
        return majorComparison != 0 ? majorComparison : Minor.CompareTo(other.Minor);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"{Major.ToString(CultureInfo.InvariantCulture)}.{Minor.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Determines whether the left version is less than the right version.</summary>
    public static bool operator <(HostApiVersion left, HostApiVersion right) => left.CompareTo(right) < 0;

    /// <summary>Determines whether the left version is less than or equal to the right version.</summary>
    public static bool operator <=(HostApiVersion left, HostApiVersion right) => left.CompareTo(right) <= 0;

    /// <summary>Determines whether the left version is greater than the right version.</summary>
    public static bool operator >(HostApiVersion left, HostApiVersion right) => left.CompareTo(right) > 0;

    /// <summary>Determines whether the left version is greater than or equal to the right version.</summary>
    public static bool operator >=(HostApiVersion left, HostApiVersion right) => left.CompareTo(right) >= 0;
}
