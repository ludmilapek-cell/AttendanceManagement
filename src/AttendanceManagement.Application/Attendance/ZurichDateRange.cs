using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.Application.Attendance;

/// <summary>
/// An inclusive range of Zurich calendar days, as instants [Start, End). Converted with the Europe/Zurich rules,
/// so days of 23 or 25 hours (DST changes) are handled correctly. Uses no clock.
/// </summary>
public sealed record ZurichDateRange(DateOnly From, DateOnly To, DateTimeOffset Start, DateTimeOffset End)
{
    public const int MaxDays = 62;

    public static ZurichDateRangeResult Create(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            return ZurichDateRangeResult.Invalid;
        }

        if (to.DayNumber - from.DayNumber + 1 > MaxDays)
        {
            return ZurichDateRangeResult.TooLarge;
        }

        return new ZurichDateRangeResult.Valid(new ZurichDateRange(
            from, to, ZurichTimeZone.StartOfDay(from), ZurichTimeZone.StartOfDay(to.AddDays(1))));
    }
}

public abstract record ZurichDateRangeResult
{
    private ZurichDateRangeResult()
    {
    }

    public static readonly ZurichDateRangeResult Invalid = new InvalidRange();
    public static readonly ZurichDateRangeResult TooLarge = new TooLargeRange();

    public sealed record Valid(ZurichDateRange Range) : ZurichDateRangeResult;

    public sealed record InvalidRange : ZurichDateRangeResult;

    public sealed record TooLargeRange : ZurichDateRangeResult;
}
