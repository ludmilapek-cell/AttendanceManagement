namespace AttendanceManagement.Domain;

internal static class Guard
{
    public static string RequiredText(string? value, int maxLength, string paramName)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("A value is required.", paramName);
        }

        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"The value must be at most {maxLength} characters.", paramName);
        }

        return trimmed;
    }

    public static string? OptionalText(string? value, int maxLength, string paramName)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : RequiredText(trimmed, maxLength, paramName);
    }

    public static Guid RequiredId(Guid value, string paramName) =>
        value == Guid.Empty ? throw new ArgumentException("An id is required.", paramName) : value;
}
