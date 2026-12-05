using AttendanceManagement.Domain.Attendance;

namespace AttendanceManagement.Application.Attendance;

/// <summary>
/// Persistence of shifts, scoped to the current tenant. Write methods translate database constraint
/// violations into results, so concurrency is settled by the database (design D2, D12).
/// </summary>
public interface IShiftRepository
{
    /// <summary>The employee's open shift, tracked for a later <see cref="SaveClosedShiftAsync"/>.</summary>
    Task<Shift?> FindOpenAsync(Guid employeeId, CancellationToken cancellationToken);

    /// <summary>A shift of the current tenant by id, read-only.</summary>
    Task<Shift?> FindAsync(Guid shiftId, CancellationToken cancellationToken);

    /// <summary>The employee's most recent shift (open or closed), read-only.</summary>
    Task<Shift?> FindLatestAsync(Guid employeeId, CancellationToken cancellationToken);

    /// <summary>Inserts a new open shift in one statement.</summary>
    /// <returns><see cref="AddShiftResult.OpenShiftExists"/> when the "one open shift" index rejected it.</returns>
    Task<AddShiftResult> AddOpenShiftAsync(Shift shift, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a shift obtained from <see cref="FindOpenAsync"/> and closed with <see cref="Shift.Close"/>,
    /// in one UPDATE guarded by the row version.
    /// </summary>
    Task<SaveShiftResult> SaveClosedShiftAsync(Shift shift, CancellationToken cancellationToken);

    /// <summary>
    /// Shifts whose clock-in is in [<paramref name="from"/>, <paramref name="to"/>), newest first. With
    /// <paramref name="includeOpenFromEarlier"/>, also open shifts that started before <paramref name="from"/>
    /// (forgotten clock-outs that are still running during the range).
    /// </summary>
    Task<IReadOnlyList<Shift>> ListAsync(
        Guid? employeeId, DateTimeOffset from, DateTimeOffset to, bool includeOpenFromEarlier, CancellationToken cancellationToken);
}

public enum AddShiftResult
{
    Added,
    OpenShiftExists,
}

public enum SaveShiftResult
{
    Saved,

    /// <summary>Another request changed the shift first (for example a concurrent clock-out).</summary>
    ConcurrencyConflict,

    /// <summary>The database CHECK rejected a clock-out earlier than the clock-in (defence in depth).</summary>
    ClockOutBeforeClockIn,
}
