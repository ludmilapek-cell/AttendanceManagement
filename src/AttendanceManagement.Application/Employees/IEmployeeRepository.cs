using AttendanceManagement.Domain.Employees;

namespace AttendanceManagement.Application.Employees;

/// <summary>Persistence of employees, scoped to the current tenant.</summary>
public interface IEmployeeRepository
{
    /// <summary>The employee with this id in the current tenant (tracked), or null (also for other tenants' employees).</summary>
    Task<Employee?> FindAsync(Guid employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the employee exists in the current tenant and is active, read fresh from the database (not from an
    /// entity already loaded by <see cref="FindAsync"/>).
    /// </summary>
    Task<bool> IsActiveAsync(Guid employeeId, CancellationToken cancellationToken);

    /// <summary>Saves changes to an employee obtained from <see cref="FindAsync"/>.</summary>
    Task<SaveEmployeeResult> SaveAsync(Employee employee, CancellationToken cancellationToken);
}

public enum SaveEmployeeResult
{
    Saved,
    EmployeeNumberTaken,
}
