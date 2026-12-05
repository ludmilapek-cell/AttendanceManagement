using AttendanceManagement.Api.Errors;
using AttendanceManagement.Application.Attendance;

namespace AttendanceManagement.Api.Attendance;

/// <summary>The <c>from</c>/<c>to</c> query parameters: Zurich-local dates, inclusive, at most 62 days.</summary>
internal static class DateRangeQuery
{
    public static ZurichDateRangeResult? Parse(DateOnly? from, DateOnly? to) =>
        from is { } f && to is { } t ? ZurichDateRange.Create(f, t) : null;

    public static IResult Problem(DateOnly? from, DateOnly? to) => Parse(from, to) switch
    {
        ZurichDateRangeResult.TooLargeRange => ApiProblems.RangeTooLarge(ZurichDateRange.MaxDays),
        null => ApiProblems.Validation("from", "'from' and 'to' are required (dates as yyyy-MM-dd, Europe/Zurich)."),
        _ => ApiProblems.InvalidRange(),
    };
}
