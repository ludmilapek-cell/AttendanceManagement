using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using AttendanceManagement.Api.Infrastructure;
using AttendanceManagement.Application.Attendance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AttendanceManagement.Api.Attendance;

/// <summary>
/// Punches and shifts of the signed-in employee. No body and no employee id: the employee comes from the cookie's
/// claims and the time only from the external provider (design sections 5–7).
/// </summary>
[ApiController]
[Route("api/attendance")]
[Authorize(Policy = AuthPolicies.Employee)]
public sealed class AttendanceController(AttendanceService service, ShiftMapper mapper, ILogger<AttendanceController> logger)
    : ControllerBase
{
    [HttpGet("status")]
    public async Task<IResult> StatusAsync(CancellationToken cancellationToken)
    {
        var open = await service.GetOpenShiftAsync(User.GetEmployeeId(), cancellationToken);
        return TypedResults.Ok(new StatusResponse(open is null ? "clockedOut" : "clockedIn", open is null ? null : mapper.ToDto(open)));
    }

    /// <remarks>
    /// The request's cancellation token cancels the time call if the client leaves; the write itself is never
    /// cancelled (D13).
    /// </remarks>
    [HttpPost("clock-in")]
    [EnableRateLimiting(RateLimitPolicies.Punch)]
    public async Task<IResult> ClockInAsync(CancellationToken cancellationToken) =>
        await service.ClockInAsync(User.GetEmployeeId(), cancellationToken) switch
        {
            ClockInResult.ClockedIn r => TypedResults.Created($"/api/attendance/shifts/{r.Shift.Id}", mapper.ToDto(r.Shift)),
            ClockInResult.AlreadyClockedIn r => ApiProblems.Problem(StatusCodes.Status409Conflict, "already_clocked_in",
                "You are already clocked in.",
                extra: new Dictionary<string, object?> { ["openShift"] = r.OpenShift is null ? null : mapper.ToDto(r.OpenShift) }),
            ClockInResult.EmployeeInactive => EmployeeInactive(),
            ClockInResult.TimeInconsistent r => TimeInconsistent(() => ApiLog.ClockInBeforePreviousClockOut(logger, r.PreviousShiftId)),
            _ => throw new InvalidOperationException("Unknown clock-in result."),
        };

    [HttpPost("clock-out")]
    [EnableRateLimiting(RateLimitPolicies.Punch)]
    public async Task<IResult> ClockOutAsync(CancellationToken cancellationToken) =>
        await service.ClockOutAsync(User.GetEmployeeId(), cancellationToken) switch
        {
            ClockOutResult.ClockedOut r => TypedResults.Ok(mapper.ToDto(r.Shift)),
            ClockOutResult.NotClockedIn r => ApiProblems.Problem(StatusCodes.Status409Conflict, "not_clocked_in", "You are not clocked in.",
                extra: new Dictionary<string, object?> { ["lastShift"] = r.LastShift is null ? null : mapper.ToDto(r.LastShift) }),
            ClockOutResult.EmployeeInactive => EmployeeInactive(),
            ClockOutResult.TimeInconsistent r => TimeInconsistent(() => ApiLog.ClockOutBeforeClockIn(logger, r.ShiftId)),
            _ => throw new InvalidOperationException("Unknown clock-out result."),
        };

    [HttpGet("shifts")]
    public async Task<IResult> ListShiftsAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        if (DateRangeQuery.Parse(from, to) is not ZurichDateRangeResult.Valid valid)
        {
            return DateRangeQuery.Problem(from, to);
        }

        var shifts = await service.ListShiftsAsync(User.GetEmployeeId(), valid.Range, cancellationToken);
        return TypedResults.Ok(new ShiftsResponse(shifts.Select(mapper.ToDto).ToList()));
    }

    [HttpGet("shifts/{id:guid}")]
    public async Task<IResult> GetShiftAsync(Guid id, CancellationToken cancellationToken) =>
        await service.FindShiftAsync(User.GetEmployeeId(), id, cancellationToken) is { } shift
            ? TypedResults.Ok(mapper.ToDto(shift))
            : ApiProblems.NotFound();

    private static IResult TimeInconsistent(Action log)
    {
        log();
        return new TimeSourceProblemResult("time_source_inconsistent", TimeSpan.FromSeconds(5));
    }

    private static IResult EmployeeInactive() =>
        ApiProblems.Problem(StatusCodes.Status403Forbidden, "employee_inactive", "Your employee account is inactive.");
}
