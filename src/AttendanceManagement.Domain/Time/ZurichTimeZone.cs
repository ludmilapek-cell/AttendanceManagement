namespace AttendanceManagement.Domain.Time;

/// <summary>
/// The Europe/Zurich time zone rules (CET +01:00 / CEST +02:00).
/// Uses only the time zone <em>rules</em> (IANA tz data), never the system clock.
/// </summary>
public static class ZurichTimeZone
{
    public const string Id = "Europe/Zurich";

    public static TimeZoneInfo Info { get; } = TimeZoneInfo.FindSystemTimeZoneById(Id);

    public static readonly TimeSpan StandardOffset = TimeSpan.FromHours(1);
    public static readonly TimeSpan DaylightOffset = TimeSpan.FromHours(2);

    /// <summary>The UTC offset that Zurich uses at the given instant.</summary>
    public static TimeSpan OffsetAt(DateTimeOffset instant) => Info.GetUtcOffset(instant);
}
