using AttendanceManagement.Application.Employees;
using AttendanceManagement.Domain.Employees;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Persistence.Repositories;

internal sealed class EmployeeRepository(AttendanceDbContext db) : IEmployeeRepository
{
    internal const string EmployeeNumberIndex = "UX_Employees_TenantId_EmployeeNumber";

    public Task<Employee?> FindAsync(Guid employeeId, CancellationToken cancellationToken) =>
        db.Employees.SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);

    public Task<bool> IsActiveAsync(Guid employeeId, CancellationToken cancellationToken) =>
        db.Employees.AsNoTracking().Where(e => e.Id == employeeId).Select(e => e.IsActive).SingleOrDefaultAsync(cancellationToken);

    public async Task<SaveEmployeeResult> SaveAsync(Employee employee, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return SaveEmployeeResult.Saved;
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex, EmployeeNumberIndex))
        {
            await db.Entry(employee).ReloadAsync(cancellationToken);
            return SaveEmployeeResult.EmployeeNumberTaken;
        }
    }
}
