using AttendanceManagement.Application.Employees;
using AttendanceManagement.Domain.Employees;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Persistence.Repositories;

internal sealed class EmployeeRepository(AttendanceDbContext db) : IEmployeeRepository
{
    public Task<Employee?> FindAsync(Guid employeeId, CancellationToken cancellationToken) =>
        db.Employees.SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
}
