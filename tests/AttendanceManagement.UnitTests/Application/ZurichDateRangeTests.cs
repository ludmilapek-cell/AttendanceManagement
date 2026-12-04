using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.UnitTests.Application;

public class ZurichDateRangeTests
{
    [Fact]
    public void Start_of_day_uses_the_offset_of_that_day()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.FromHours(1)), ZurichTimeZone.StartOfDay(new DateOnly(2026, 12, 4)));
        Assert.Equal(new DateTimeOffset(2026, 7, 15, 0, 0, 0, TimeSpan.FromHours(2)), ZurichTimeZone.StartOfDay(new DateOnly(2026, 7, 15)));
    }

    [Fact]
    public void A_single_day_spans_midnight_to_midnight()
    {
        var range = Valid(new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 4));

        Assert.Equal(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.FromHours(1)), range.Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.FromHours(1)), range.End);
    }

    [Fact]
    public void The_day_clocks_fall_back_has_25_hours_and_the_day_they_spring_forward_23()
    {
        var fallBack = Valid(new DateOnly(2026, 10, 25), new DateOnly(2026, 10, 25));
        var springForward = Valid(new DateOnly(2027, 3, 28), new DateOnly(2027, 3, 28));

        Assert.Equal(TimeSpan.FromHours(25), fallBack.End - fallBack.Start);
        Assert.Equal(TimeSpan.FromHours(23), springForward.End - springForward.Start);
    }

    [Fact]
    public void To_before_from_is_invalid() =>
        Assert.IsType<ZurichDateRangeResult.InvalidRange>(ZurichDateRange.Create(new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 4)));

    [Fact]
    public void At_most_62_days_are_allowed()
    {
        var from = new DateOnly(2026, 1, 1);

        Assert.IsType<ZurichDateRangeResult.Valid>(ZurichDateRange.Create(from, from.AddDays(61)));
        Assert.IsType<ZurichDateRangeResult.TooLargeRange>(ZurichDateRange.Create(from, from.AddDays(62)));
    }

    private static ZurichDateRange Valid(DateOnly from, DateOnly to) =>
        Assert.IsType<ZurichDateRangeResult.Valid>(ZurichDateRange.Create(from, to)).Range;
}
