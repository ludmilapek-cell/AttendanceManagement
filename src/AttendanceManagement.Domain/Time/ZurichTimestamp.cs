namespace AttendanceManagement.Domain.Time;

/// <summary>
/// A point in time obtained from the external Europe/Zurich time provider, with the provider's name as evidence.
/// This is the only type a <see cref="Attendance.Shift"/> accepts for punch times, so a server- or client-side
/// <see cref="DateTimeOffset"/> can't be passed in by accident.
/// </summary>
public sealed record ZurichTimestamp
{
    public const int SourceMaxLength = 64;

    private ZurichTimestamp(DateTimeOffset value, string source)
    {
        Value = value;
        Source = source;
    }

    /// <summary>The instant, carrying the Zurich UTC offset that applied at that moment.</summary>
    public DateTimeOffset Value { get; }

    /// <summary>Name of the time provider that produced the value, for example "timeapi.io".</summary>
    public string Source { get; }

    /// <summary>
    /// Creates a timestamp after checking that its offset is exactly the Zurich offset at that instant
    /// (+01:00 in winter, +02:00 in summer). Anything else means the provider's answer is unusable.
    /// </summary>
    /// <exception cref="ArgumentException">The offset or source is invalid.</exception>
    public static ZurichTimestamp Create(DateTimeOffset value, string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new ArgumentException("A time source name is required.", nameof(source));
        }

        if (source.Length > SourceMaxLength)
        {
            throw new ArgumentException($"The time source name must be at most {SourceMaxLength} characters.", nameof(source));
        }

        if (value.Offset != ZurichTimeZone.StandardOffset && value.Offset != ZurichTimeZone.DaylightOffset)
        {
            throw new ArgumentException($"Offset {value.Offset} is not a Europe/Zurich offset (+01:00 or +02:00).", nameof(value));
        }

        var expected = ZurichTimeZone.OffsetAt(value);
        if (value.Offset != expected)
        {
            throw new ArgumentException(
                $"Offset {value.Offset} does not match the Europe/Zurich offset {expected} at {value.UtcDateTime:O}.",
                nameof(value));
        }

        return new ZurichTimestamp(value, source.Trim());
    }

    public override string ToString() => $"{Value:O} ({Source})";
}
