using AttendanceManagement.Application.Employees;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Domain.Attendance;

namespace AttendanceManagement.Application.Attendance;

/// <summary>
/// Clock in / clock out (design section 7). Order: read (no transaction) → external time call (no DB resources
/// held) → one single-statement write. A failed time call throws <see cref="TimeSourceException"/> before anything
/// is written. The write uses <see cref="CancellationToken.None"/> so a held, valid timestamp is never half-applied.
/// </summary>
public sealed class AttendanceService(IEmployeeRepository employees, IShiftRepository shifts, IZurichTimeSource timeSource)
{
    public async Task<ClockInResult> ClockInAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var employee = await employees.FindAsync(employeeId, cancellationToken);
        if (employee is not { IsActive: true })
        {
            return new ClockInResult.EmployeeInactive();
        }

        if (await shifts.FindOpenAsync(employeeId, cancellationToken) is { } open)
        {
            return new ClockInResult.AlreadyClockedIn(open); // no time call needed
        }

        // No shift is open, so the latest shift (if any) is closed: the new one must not start before it ended.
        var previous = await shifts.FindLatestAsync(employeeId, cancellationToken);

        var now = await timeSource.GetCurrentAsync(cancellationToken);

        if (previous?.ClockOutAt is { } previousClockOut && now.Value < previousClockOut)
        {
            // Provider skew (consecutive punches from different providers) or a clock step. Overlapping shifts
            // would pay the same time twice, so nothing is written and nothing is clamped (no other provider is asked).
            return new ClockInResult.TimeInconsistent(previous.Id);
        }

        // An admin may have deactivated the employee during the time call. Deactivation refuses while a shift is
        // open, so the insert must not land after it: re-check right before writing (see also DeactivateAsync).
        if (!await employees.IsActiveAsync(employeeId, CancellationToken.None))
        {
            return new ClockInResult.EmployeeInactive();
        }

        var shift = Shift.Open(employee.TenantId, employee.Id, now);
        return await shifts.AddOpenShiftAsync(shift, CancellationToken.None) switch
        {
            AddShiftResult.Added => new ClockInResult.ClockedIn(shift),
            _ => new ClockInResult.AlreadyClockedIn(
                await shifts.FindOpenAsync(employeeId, CancellationToken.None)
                ?? throw new InvalidOperationException("Open shift disappeared after a uniqueness conflict.")),
        };
    }

    public async Task<ClockOutResult> ClockOutAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var employee = await employees.FindAsync(employeeId, cancellationToken);
        if (employee is not { IsActive: true })
        {
            return new ClockOutResult.EmployeeInactive();
        }

        var open = await shifts.FindOpenAsync(employeeId, cancellationToken);
        if (open is null)
        {
            return new ClockOutResult.NotClockedIn(await shifts.FindLatestAsync(employeeId, cancellationToken));
        }

        var now = await timeSource.GetCurrentAsync(cancellationToken);

        switch (open.Close(now))
        {
            case CloseShiftResult.ClockOutBeforeClockIn:
                return new ClockOutResult.TimeInconsistent(open.Id);
            case CloseShiftResult.AlreadyClosed:
                return new ClockOutResult.NotClockedIn(open);
        }

        return await shifts.SaveClosedShiftAsync(open, CancellationToken.None) switch
        {
            SaveShiftResult.Saved => new ClockOutResult.ClockedOut(open),
            SaveShiftResult.ClockOutBeforeClockIn => new ClockOutResult.TimeInconsistent(open.Id),
            _ => new ClockOutResult.NotClockedIn(await shifts.FindLatestAsync(employeeId, CancellationToken.None)),
        };
    }

    /// <summary>The employee's open shift, or null when clocked out.</summary>
    public Task<Shift?> GetOpenShiftAsync(Guid employeeId, CancellationToken cancellationToken) =>
        shifts.FindOpenAsync(employeeId, cancellationToken);

    public Task<IReadOnlyList<Shift>> ListShiftsAsync(Guid? employeeId, ZurichDateRange range, CancellationToken cancellationToken) =>
        shifts.ListAsync(employeeId, range.Start, range.End, includeOpenFromEarlier: false, cancellationToken);

    /// <summary>One shift of the employee, or null (also for other employees' or tenants' shifts).</summary>
    public async Task<Shift?> FindShiftAsync(Guid employeeId, Guid shiftId, CancellationToken cancellationToken) =>
        await shifts.FindAsync(shiftId, cancellationToken) is { } shift && shift.EmployeeId == employeeId ? shift : null;
}
