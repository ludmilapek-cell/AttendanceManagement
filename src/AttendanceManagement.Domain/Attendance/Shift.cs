using AttendanceManagement.Domain.Time;

namespace AttendanceManagement.Domain.Attendance;

/// <summary>
/// One work period of an employee, from clock-in to clock-out.
/// Both times come only from the external Europe/Zurich time provider (<see cref="ZurichTimestamp"/>).
/// </summary>
/// <remarks>
/// Invariants (analysis section 4): at most one open shift per employee (also a filtered unique index),
/// clock-out at or after clock-in (also a CHECK constraint), times are never clamped or adjusted,
/// and a closed shift is never reopened or changed.
/// </remarks>
public sealed class Shift : ITenantOwned
{
    private Shift()
    {
        ClockInSource = string.Empty;
    }

    /// <summary>Assigned by persistence when the shift is first saved.</summary>
    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid EmployeeId { get; private set; }

    /// <summary>Clock-in instant with the Zurich offset reported by the provider.</summary>
    public DateTimeOffset ClockInAt { get; private set; }

    public string ClockInSource { get; private set; }

    public DateTimeOffset? ClockOutAt { get; private set; }

    public string? ClockOutSource { get; private set; }

    public bool IsOpen => ClockOutAt is null;

    /// <summary>
    /// Worked time as the difference between two instants, so it is correct across DST changes.
    /// Null while the shift is open.
    /// </summary>
    public TimeSpan? Duration => ClockOutAt - ClockInAt;

    public static Shift Open(Guid tenantId, Guid employeeId, ZurichTimestamp clockIn)
    {
        ArgumentNullException.ThrowIfNull(clockIn);

        return new Shift
        {
            TenantId = Guard.RequiredId(tenantId, nameof(tenantId)),
            EmployeeId = Guard.RequiredId(employeeId, nameof(employeeId)),
            ClockInAt = clockIn.Value,
            ClockInSource = clockIn.Source,
        };
    }

    /// <summary>
    /// Closes the shift. Never clamps: a clock-out earlier than the clock-in (provider skew or clock step)
    /// is rejected and the shift is left unchanged.
    /// </summary>
    public CloseShiftResult Close(ZurichTimestamp clockOut)
    {
        ArgumentNullException.ThrowIfNull(clockOut);

        if (!IsOpen)
        {
            return CloseShiftResult.AlreadyClosed;
        }

        if (clockOut.Value < ClockInAt)
        {
            return CloseShiftResult.ClockOutBeforeClockIn;
        }

        ClockOutAt = clockOut.Value;
        ClockOutSource = clockOut.Source;
        return CloseShiftResult.Closed;
    }
}

public enum CloseShiftResult
{
    Closed,
    AlreadyClosed,
    ClockOutBeforeClockIn,
}
