using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Persistence.Repositories;

/// <summary>
/// Each write is a single statement (INSERT or UPDATE) without an explicit transaction. Races are settled by the
/// filtered unique index, the CHECK constraints and the row version, and translated to results here (design D12).
/// </summary>
internal sealed class ShiftRepository(AttendanceDbContext db) : IShiftRepository
{
    public Task<Shift?> FindOpenAsync(Guid employeeId, CancellationToken cancellationToken) =>
        db.Shifts.SingleOrDefaultAsync(s => s.EmployeeId == employeeId && s.ClockOutAt == null, cancellationToken);

    public Task<Shift?> FindAsync(Guid shiftId, CancellationToken cancellationToken) =>
        db.Shifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shiftId, cancellationToken);

    public Task<Shift?> FindLatestAsync(Guid employeeId, CancellationToken cancellationToken) =>
        db.Shifts.AsNoTracking()
            .Where(s => s.EmployeeId == employeeId)
            .OrderByDescending(s => s.ClockInAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<AddShiftResult> AddOpenShiftAsync(Shift shift, CancellationToken cancellationToken)
    {
        var entry = db.Shifts.Add(shift);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return AddShiftResult.Added;
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex, ShiftConfiguration.OpenShiftPerEmployeeIndex))
        {
            entry.State = EntityState.Detached;
            return AddShiftResult.OpenShiftExists;
        }
    }

    public async Task<SaveShiftResult> SaveClosedShiftAsync(Shift shift, CancellationToken cancellationToken)
    {
        var entry = db.Entry(shift);
        if (entry.State == EntityState.Detached)
        {
            throw new InvalidOperationException("The shift must be loaded with FindOpenAsync before it is saved.");
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return SaveShiftResult.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            entry.State = EntityState.Detached;
            return SaveShiftResult.ConcurrencyConflict;
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsConstraintViolation(ex, ShiftConfiguration.ClockOutAfterClockInCheck))
        {
            entry.State = EntityState.Detached;
            return SaveShiftResult.ClockOutBeforeClockIn;
        }
    }

    public async Task<IReadOnlyList<Shift>> ListAsync(
        Guid? employeeId, DateTimeOffset from, DateTimeOffset to, bool includeOpenFromEarlier, CancellationToken cancellationToken)
    {
        var query = includeOpenFromEarlier
            ? db.Shifts.AsNoTracking().Where(s => (s.ClockInAt >= from || s.ClockOutAt == null) && s.ClockInAt < to)
            : db.Shifts.AsNoTracking().Where(s => s.ClockInAt >= from && s.ClockInAt < to);
        if (employeeId is { } id)
        {
            query = query.Where(s => s.EmployeeId == id);
        }

        return await query.OrderByDescending(s => s.ClockInAt).ToListAsync(cancellationToken);
    }
}
