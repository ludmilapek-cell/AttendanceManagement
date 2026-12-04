using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.IntegrationTests.Persistence;

/// <summary>Fixed Zurich timestamps for tests (never from a clock).</summary>
internal static class Zurich
{
    public static ZurichTimestamp At(int year, int month, int day, int hour, int minute, int offsetHours, string source = "timeapi.io") =>
        ZurichTimestamp.Create(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(offsetHours)), source);
}
