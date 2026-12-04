using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Application.Employees;
using AttendanceManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Employees;

/// <summary>Employee read model for admins. Starts from the tenant-filtered Employees set.</summary>
internal sealed class EmployeeDirectory(AttendanceDbContext db) : IEmployeeDirectory
{
    public async Task<IReadOnlyList<EmployeeSummary>> ListAsync(bool includeInactive, CancellationToken cancellationToken)
    {
        var employees = db.Employees.AsNoTracking();
        if (!includeInactive)
        {
            employees = employees.Where(e => e.IsActive);
        }

        return await Project(employees.OrderBy(e => e.DisplayName)).ToListAsync(cancellationToken);
    }

    public Task<EmployeeSummary?> GetAsync(Guid employeeId, CancellationToken cancellationToken) =>
        Project(db.Employees.AsNoTracking().Where(e => e.Id == employeeId)).SingleOrDefaultAsync(cancellationToken);

    // Filter and order on Employee before this projection: EF can't translate members of the projected record.
    private IQueryable<EmployeeSummary> Project(IQueryable<Domain.Employees.Employee> employees)
    {
        var adminRoleIds = db.Roles.Where(r => r.Name == AppRoles.TenantAdmin).Select(r => r.Id);

        return from e in employees
               join u in db.Users on e.UserId equals u.Id
               select new EmployeeSummary(
                   e.Id,
                   e.UserId,
                   e.DisplayName,
                   u.Email,
                   e.EmployeeNumber,
                   e.IsActive,
                   db.UserRoles.Any(ur => ur.UserId == u.Id && adminRoleIds.Contains(ur.RoleId)),
                   db.Shifts.Any(s => s.EmployeeId == e.Id && s.ClockOutAt == null));
    }
}
