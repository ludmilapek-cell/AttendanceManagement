using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.UnitTests.Domain;

/// <summary>Builds Zurich timestamps for tests from an explicit local time and offset (never from a clock).</summary>
internal static class Zurich
{
    public static DateTimeOffset At(int year, int month, int day, int hour, int minute, int offsetHours) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(offsetHours));

    public static ZurichTimestamp Timestamp(int year, int month, int day, int hour, int minute, int offsetHours, string source = "test-provider") =>
        ZurichTimestamp.Create(At(year, month, day, hour, minute, offsetHours), source);
}
