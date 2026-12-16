using System.Collections;
using System.Globalization;

namespace DotRack.Core.Parsing;

/// <summary>
/// Provides strong-typed scalar and collection value conversion for command options and arguments.
/// </summary>
internal static class ValueConverter
{
    public static bool IsCollectionType(Type type, out Type elementType)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type == typeof(string))
        {
            elementType = type;
            return false;
        }

        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return true;
        }

        if (type.IsGenericType)
        {
            var genericDefinition = type.GetGenericTypeDefinition();
            if (genericDefinition == typeof(List<>) ||
                genericDefinition == typeof(IList<>) ||
                genericDefinition == typeof(ICollection<>) ||
                genericDefinition == typeof(IReadOnlyList<>) ||
                genericDefinition == typeof(IReadOnlyCollection<>) ||
                genericDefinition == typeof(IEnumerable<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }
        }

        elementType = type;
        return false;
    }

    public static bool IsSupportedScalarType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying == typeof(string) ||
               underlying == typeof(bool) ||
               underlying == typeof(byte) ||
               underlying == typeof(short) ||
               underlying == typeof(int) ||
               underlying == typeof(long) ||
               underlying == typeof(uint) ||
               underlying == typeof(ulong) ||
               underlying == typeof(float) ||
               underlying == typeof(double) ||
               underlying == typeof(decimal) ||
               underlying == typeof(Guid) ||
               underlying == typeof(TimeSpan) ||
               underlying == typeof(DateTimeOffset) ||
               underlying == typeof(DateTime) ||
               underlying == typeof(DateOnly) ||
               underlying == typeof(TimeOnly) ||
               underlying == typeof(Uri) ||
               underlying == typeof(FileInfo) ||
               underlying == typeof(DirectoryInfo) ||
               underlying.IsEnum;
    }

    public static bool IsSupportedType(Type type)
    {
        if (IsCollectionType(type, out var elementType))
        {
            return IsSupportedScalarType(elementType);
        }

        return IsSupportedScalarType(type);
    }

    public static bool TryConvertSingle(
        string rawValue,
        Type targetType,
        out object? converted,
        out string? errorMessage)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying == typeof(string))
        {
            converted = rawValue;
            errorMessage = null;
            return true;
        }

        if (underlying == typeof(bool))
        {
            if (bool.TryParse(rawValue, out var boolVal))
            {
                converted = boolVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a boolean ('true' or 'false').";
            return false;
        }

        if (underlying == typeof(int))
        {
            if (int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
            {
                converted = intVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a 32-bit integer.";
            return false;
        }

        if (underlying == typeof(long))
        {
            if (long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
            {
                converted = longVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a 64-bit integer.";
            return false;
        }

        if (underlying == typeof(short))
        {
            if (short.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shortVal))
            {
                converted = shortVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a 16-bit integer.";
            return false;
        }

        if (underlying == typeof(byte))
        {
            if (byte.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var byteVal))
            {
                converted = byteVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as an unsigned byte.";
            return false;
        }

        if (underlying == typeof(uint))
        {
            if (uint.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var uintVal))
            {
                converted = uintVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as an unsigned 32-bit integer.";
            return false;
        }

        if (underlying == typeof(ulong))
        {
            if (ulong.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ulongVal))
            {
                converted = ulongVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as an unsigned 64-bit integer.";
            return false;
        }

        if (underlying == typeof(float))
        {
            if (float.TryParse(rawValue, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var floatVal))
            {
                converted = floatVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a single-precision number.";
            return false;
        }

        if (underlying == typeof(double))
        {
            if (double.TryParse(rawValue, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var doubleVal))
            {
                converted = doubleVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a floating-point number.";
            return false;
        }

        if (underlying == typeof(decimal))
        {
            if (decimal.TryParse(rawValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var decimalVal))
            {
                converted = decimalVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a decimal number.";
            return false;
        }

        if (underlying.IsEnum)
        {
            if (!string.IsNullOrWhiteSpace(rawValue) &&
                Enum.TryParse(underlying, rawValue, ignoreCase: true, out var enumVal) &&
                enumVal is not null &&
                (Enum.IsDefined(underlying, enumVal) || underlying.IsDefined(typeof(FlagsAttribute), inherit: false)))
            {
                converted = enumVal;
                errorMessage = null;
                return true;
            }

            var allowedNames = string.Join(", ", Enum.GetNames(underlying));
            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as {underlying.Name}. Allowed values: {allowedNames}.";
            return false;
        }

        if (underlying == typeof(Guid))
        {
            if (Guid.TryParse(rawValue, out var guidVal))
            {
                converted = guidVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a GUID.";
            return false;
        }

        if (underlying == typeof(TimeSpan))
        {
            if (TimeSpan.TryParse(rawValue, CultureInfo.InvariantCulture, out var tsVal))
            {
                converted = tsVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a TimeSpan.";
            return false;
        }

        if (underlying == typeof(DateTimeOffset))
        {
            if (DateTimeOffset.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtoVal))
            {
                converted = dtoVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a DateTimeOffset.";
            return false;
        }

        if (underlying == typeof(DateTime))
        {
            if (DateTime.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtVal))
            {
                converted = dtVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a DateTime.";
            return false;
        }

        if (underlying == typeof(DateOnly))
        {
            if (DateOnly.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnlyVal))
            {
                converted = dateOnlyVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a DateOnly.";
            return false;
        }

        if (underlying == typeof(TimeOnly))
        {
            if (TimeOnly.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timeOnlyVal))
            {
                converted = timeOnlyVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a TimeOnly.";
            return false;
        }

        if (underlying == typeof(Uri))
        {
            if (!string.IsNullOrWhiteSpace(rawValue) &&
                Uri.TryCreate(rawValue, UriKind.RelativeOrAbsolute, out var uriVal))
            {
                converted = uriVal;
                errorMessage = null;
                return true;
            }

            converted = null;
            errorMessage = $"Cannot parse '{rawValue}' as a URI.";
            return false;
        }

        if (underlying == typeof(FileInfo))
        {
            if (!string.IsNullOrWhiteSpace(rawValue))
            {
                try
                {
                    converted = new FileInfo(rawValue);
                    errorMessage = null;
                    return true;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    converted = null;
                    errorMessage = $"Invalid file path '{rawValue}': {ex.Message}";
                    return false;
                }
            }

            converted = null;
            errorMessage = "File path cannot be empty.";
            return false;
        }

        if (underlying == typeof(DirectoryInfo))
        {
            if (!string.IsNullOrWhiteSpace(rawValue))
            {
                try
                {
                    converted = new DirectoryInfo(rawValue);
                    errorMessage = null;
                    return true;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    converted = null;
                    errorMessage = $"Invalid directory path '{rawValue}': {ex.Message}";
                    return false;
                }
            }

            converted = null;
            errorMessage = "Directory path cannot be empty.";
            return false;
        }

        converted = null;
        errorMessage = $"Unsupported target type '{targetType.Name}'.";
        return false;
    }

    public static bool TryConvertCollection(
        IReadOnlyList<string> rawValues,
        Type targetCollectionType,
        out object? converted,
        out string? errorMessage)
    {
        if (!IsCollectionType(targetCollectionType, out var elementType))
        {
            converted = null;
            errorMessage = $"Type '{targetCollectionType.Name}' is not a supported collection type.";
            return false;
        }

        if (targetCollectionType.IsArray)
        {
            var array = Array.CreateInstance(elementType, rawValues.Count);
            for (var i = 0; i < rawValues.Count; i++)
            {
                if (!TryConvertSingle(rawValues[i], elementType, out var item, out errorMessage))
                {
                    converted = null;
                    return false;
                }

                array.SetValue(item, i);
            }

            converted = array;
            errorMessage = null;
            return true;
        }

        var listType = typeof(List<>).MakeGenericType(elementType);
        var list = (IList)Activator.CreateInstance(listType, rawValues.Count)!;
        for (var i = 0; i < rawValues.Count; i++)
        {
            if (!TryConvertSingle(rawValues[i], elementType, out var item, out errorMessage))
            {
                converted = null;
                return false;
            }

            list.Add(item);
        }

        converted = list;
        errorMessage = null;
        return true;
    }
}
