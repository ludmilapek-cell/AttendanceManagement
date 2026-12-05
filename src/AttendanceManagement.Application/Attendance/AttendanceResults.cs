using AttendanceManagement.Domain.Attendance;

namespace AttendanceManagement.Application.Attendance;

/// <summary>Expected outcomes of a clock-in. Time-provider failures are exceptions instead (HTTP 503).</summary>
public abstract record ClockInResult
{
    private ClockInResult()
    {
    }

    public sealed record ClockedIn(Shift Shift) : ClockInResult;

    /// <summary>The employee already has an open shift (also when a concurrent request won the race).</summary>
    public sealed record AlreadyClockedIn(Shift OpenShift) : ClockInResult;

    public sealed record EmployeeInactive : ClockInResult;

    /// <summary>
    /// The provider's time is earlier than the previous shift's clock-out (provider skew or clock step), so the new
    /// shift would overlap it. Nothing was written.
    /// </summary>
    public sealed record TimeInconsistent(Guid PreviousShiftId) : ClockInResult;
}

/// <summary>Expected outcomes of a clock-out. Time-provider failures are exceptions instead (HTTP 503).</summary>
public abstract record ClockOutResult
{
    private ClockOutResult()
    {
    }

    public sealed record ClockedOut(Shift Shift) : ClockOutResult;

    /// <summary>No open shift (also when a concurrent request closed it first). Carries the latest shift, if any.</summary>
    public sealed record NotClockedIn(Shift? LastShift) : ClockOutResult;

    public sealed record EmployeeInactive : ClockOutResult;

    /// <summary>The provider's time is earlier than the clock-in (provider skew or clock step). Nothing was written.</summary>
    public sealed record TimeInconsistent(Guid ShiftId) : ClockOutResult;
}
