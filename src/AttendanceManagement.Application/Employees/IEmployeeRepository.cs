using AttendanceManagement.Domain.Employees;

namespace AttendanceManagement.Application.Employees;

/// <summary>Persistence of employees, scoped to the current tenant.</summary>
public interface IEmployeeRepository
{
    /// <summary>The employee with this id in the current tenant, or null (also for other tenants' employees).</summary>
    Task<Employee?> FindAsync(Guid employeeId, CancellationToken cancellationToken);
}
