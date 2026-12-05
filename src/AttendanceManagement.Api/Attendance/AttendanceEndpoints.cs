using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using AttendanceManagement.Api.Infrastructure;
using AttendanceManagement.Application.Attendance;

namespace AttendanceManagement.Api.Attendance;

/// <summary>
/// Punch endpoints for the signed-in employee. They take no body and no employee id: the employee comes from the
/// cookie's claims and the time only from the external provider (design sections 5–7).
/// </summary>
internal static class AttendanceEndpoints
{
    public const string PunchRateLimitPolicy = "punch";

    public sealed record StatusResponse(string State, ShiftDto? OpenShift);

    public sealed record ShiftsResponse(IReadOnlyList<ShiftDto> Items);

    public static void MapAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/attendance").RequireAuthorization(AuthPolicies.Employee);

        group.MapGet("/status", async (HttpContext http, AttendanceService service, ShiftMapper mapper, CancellationToken ct) =>
        {
            var open = await service.GetOpenShiftAsync(http.User.GetEmployeeId(), ct);
            return TypedResults.Ok(new StatusResponse(open is null ? "clockedOut" : "clockedIn", open is null ? null : mapper.ToDto(open)));
        });

        group.MapPost("/clock-in", ClockInAsync).RequireRateLimiting(PunchRateLimitPolicy);
        group.MapPost("/clock-out", ClockOutAsync).RequireRateLimiting(PunchRateLimitPolicy);

        group.MapGet("/shifts", async (DateOnly? from, DateOnly? to, HttpContext http, AttendanceService service,
            ShiftMapper mapper, CancellationToken ct) =>
        {
            if (ParseRange(from, to) is not ZurichDateRangeResult.Valid valid)
            {
                return RangeProblem(from, to);
            }

            var shifts = await service.ListShiftsAsync(http.User.GetEmployeeId(), valid.Range, ct);
            return Results.Ok(new ShiftsResponse(shifts.Select(mapper.ToDto).ToList()));
        });

        group.MapGet("/shifts/{id:guid}", async (Guid id, HttpContext http, AttendanceService service, ShiftMapper mapper, CancellationToken ct) =>
            await service.FindShiftAsync(http.User.GetEmployeeId(), id, ct) is { } shift
                ? Results.Ok(mapper.ToDto(shift))
                : ApiProblems.NotFound());
    }

    private static async Task<IResult> ClockInAsync(
        HttpContext http, AttendanceService service, ShiftMapper mapper, ILoggerFactory loggerFactory)
    {
        // RequestAborted cancels the time call if the client leaves; the write itself is never cancelled (D13).
        return await service.ClockInAsync(http.User.GetEmployeeId(), http.RequestAborted) switch
        {
            ClockInResult.ClockedIn r => TypedResults.Created($"/api/attendance/shifts/{r.Shift.Id}", mapper.ToDto(r.Shift)),
            ClockInResult.AlreadyClockedIn r => ApiProblems.Problem(StatusCodes.Status409Conflict, "already_clocked_in",
                "You are already clocked in.", extra: new Dictionary<string, object?> { ["openShift"] = r.OpenShift is null ? null : mapper.ToDto(r.OpenShift) }),
            ClockInResult.EmployeeInactive => EmployeeInactive(),
            ClockInResult.TimeInconsistent r => TimeInconsistent(
                () => ApiLog.ClockInBeforePreviousClockOut(Logger(loggerFactory), r.PreviousShiftId)),
            _ => throw new InvalidOperationException("Unknown clock-in result."),
        };
    }

    private static async Task<IResult> ClockOutAsync(
        HttpContext http, AttendanceService service, ShiftMapper mapper, ILoggerFactory loggerFactory)
    {
        switch (await service.ClockOutAsync(http.User.GetEmployeeId(), http.RequestAborted))
        {
            case ClockOutResult.ClockedOut r:
                return TypedResults.Ok(mapper.ToDto(r.Shift));
            case ClockOutResult.NotClockedIn r:
                return ApiProblems.Problem(StatusCodes.Status409Conflict, "not_clocked_in", "You are not clocked in.",
                    extra: new Dictionary<string, object?> { ["lastShift"] = r.LastShift is null ? null : mapper.ToDto(r.LastShift) });
            case ClockOutResult.EmployeeInactive:
                return EmployeeInactive();
            case ClockOutResult.TimeInconsistent r:
                return TimeInconsistent(() => ApiLog.ClockOutBeforeClockIn(Logger(loggerFactory), r.ShiftId));
            default:
                throw new InvalidOperationException("Unknown clock-out result.");
        }
    }

    internal static ZurichDateRangeResult? ParseRange(DateOnly? from, DateOnly? to) =>
        from is { } f && to is { } t ? ZurichDateRange.Create(f, t) : null;

    internal static IResult RangeProblem(DateOnly? from, DateOnly? to) => ParseRange(from, to) switch
    {
        ZurichDateRangeResult.TooLargeRange => ApiProblems.RangeTooLarge(ZurichDateRange.MaxDays),
        null => ApiProblems.Validation("from", "'from' and 'to' are required (dates as yyyy-MM-dd, Europe/Zurich)."),
        _ => ApiProblems.InvalidRange(),
    };

    private static ILogger Logger(ILoggerFactory loggerFactory) => loggerFactory.CreateLogger("AttendanceManagement.Api.Attendance");

    private static IResult TimeInconsistent(Action log)
    {
        log();
        return new TimeSourceProblemResult("time_source_inconsistent", TimeSpan.FromSeconds(5));
    }

    private static IResult EmployeeInactive() =>
        ApiProblems.Problem(StatusCodes.Status403Forbidden, "employee_inactive", "Your employee account is inactive.");
}
