namespace HardwareDashboard.Domain;

internal static class ModelGuard
{
    public static string Identifier(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);

        if (value.Length > 128)
        {
            throw new ArgumentException("Identifiers cannot exceed 128 characters.", parameterName);
        }

        if (!string.Equals(value, value.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException("Identifiers cannot have leading or trailing whitespace.", parameterName);
        }

        foreach (var character in value)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':' or '/'))
            {
                throw new ArgumentException(
                    "Identifiers may contain only ASCII letters, digits, '-', '_', '.', ':' and '/'.",
                    parameterName);
            }
        }

        return value;
    }

    public static string DisplayText(string value, string parameterName, int maximumLength = 256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);

        if (value.Length > maximumLength)
        {
            throw new ArgumentException($"Text cannot exceed {maximumLength} characters.", parameterName);
        }

        return value.Trim();
    }

    public static DateTimeOffset Timestamp(DateTimeOffset value, string parameterName)
    {
        if (value == default)
        {
            throw new ArgumentException("A timestamp is required.", parameterName);
        }

        return value.ToUniversalTime();
    }

    public static double Finite(double value, string parameterName)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "The value must be finite.");
        }

        return value;
    }

    public static TEnum DefinedEnum<TEnum>(TEnum value, string parameterName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "The enum value is not defined.");
        }

        return value;
    }
}
