using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Persistence.Repositories;
using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.IntegrationTests.Persistence;

[Collection(SqlServerCollection.Name)]
public class TenantIsolationTests(SqlServerDatabase database)
{
    [Fact]
    public async Task Queries_only_return_the_current_tenants_rows()
    {
        var tenantA = await database.CreateTenantAsync(employeeCount: 2);
        var tenantB = await database.CreateTenantAsync(employeeCount: 1);
        await AddOpenShiftAsync(tenantA);
        await AddOpenShiftAsync(tenantB);

        await using var db = database.CreateContext(tenantA.TenantId);

        Assert.Equal(tenantA.EmployeeIds.Order(), (await db.Employees.Select(e => e.Id).ToListAsync()).Order());
        Assert.All(await db.Shifts.ToListAsync(), s => Assert.Equal(tenantA.TenantId, s.TenantId));
        Assert.Null(await new EmployeeRepository(db).FindAsync(tenantB.EmployeeId, default));
        Assert.Null(await new ShiftRepository(db).FindOpenAsync(tenantB.EmployeeId, default));
    }

    [Fact]
    public async Task Without_a_tenant_queries_return_nothing()
    {
        var tenant = await database.CreateTenantAsync();
        await AddOpenShiftAsync(tenant);

        await using var db = database.CreateContext(tenantId: null);

        Assert.Empty(await db.Employees.ToListAsync());
        Assert.Empty(await db.Shifts.ToListAsync());
    }

    [Fact]
    public async Task Writing_another_tenants_shift_is_refused_before_reaching_the_database()
    {
        var tenantA = await database.CreateTenantAsync();
        var tenantB = await database.CreateTenantAsync();
        await using var db = database.CreateContext(tenantA.TenantId);

        db.Shifts.Add(Shift.Open(tenantB.TenantId, tenantB.EmployeeId, Zurich.At(2026, 12, 4, 8, 0, 1)));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("another tenant", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Writing_without_a_tenant_is_refused()
    {
        var tenant = await database.CreateTenantAsync();
        await using var db = database.CreateContext(tenantId: null);

        db.Shifts.Add(Shift.Open(tenant.TenantId, tenant.EmployeeId, Zurich.At(2026, 12, 4, 8, 0, 1)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Shifts_are_never_deleted_and_never_move_tenant()
    {
        var tenant = await database.CreateTenantAsync();
        var other = await database.CreateTenantAsync();
        await AddOpenShiftAsync(tenant);

        await using (var db = database.CreateContext(tenant.TenantId))
        {
            db.Shifts.Remove(await db.Shifts.SingleAsync(s => s.EmployeeId == tenant.EmployeeId));
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("never deleted", ex.Message, StringComparison.Ordinal);
        }

        await using (var db = database.CreateContext(tenant.TenantId))
        {
            var shift = await db.Shifts.SingleAsync(s => s.EmployeeId == tenant.EmployeeId);
            db.Entry(shift).Property(s => s.TenantId).CurrentValue = other.TenantId;
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("can't be changed", ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Tenants_can_only_be_created_by_the_system()
    {
        var tenant = await database.CreateTenantAsync();
        await using var db = database.CreateContext(tenant.TenantId);

        db.Tenants.Add(Tenant.Create("Sneaky AG"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_rejects_an_employee_linked_to_another_tenants_user()
    {
        var tenantA = await database.CreateTenantAsync();
        var tenantB = await database.CreateTenantAsync();
        await using var db = database.CreateSystemContext(); // bypasses the app-level guard: the FK must still hold
        var userOfTenantB = SqlServerDatabase.NewUser(tenantB.TenantId); // has no employee yet
        db.Users.Add(userOfTenantB);
        await db.SaveChangesAsync();

        db.Employees.Add(Employee.Create(tenantA.TenantId, userOfTenantB.Id, "Cross Tenant", null));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_Employees_Users", ex.InnerException!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Employee_numbers_are_unique_per_tenant_only()
    {
        var tenantA = await database.CreateTenantAsync(employeeCount: 1, employeeNumberPrefix: "E-");
        var tenantB = await database.CreateTenantAsync(employeeCount: 1, employeeNumberPrefix: "E-"); // same "E-0": allowed

        await using var db = database.CreateSystemContext();
        var user = SqlServerDatabase.NewUser(tenantA.TenantId);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.Employees.Add(Employee.Create(tenantA.TenantId, user.Id, "Duplicate Number", "E-0"));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("UX_Employees_TenantId_EmployeeNumber", ex.InnerException!.Message, StringComparison.Ordinal);
        Assert.NotEqual(tenantA.TenantId, tenantB.TenantId);
    }

    [Fact]
    public async Task Emails_are_unique_across_all_tenants()
    {
        var tenantA = await database.CreateTenantAsync(employeeCount: 0);
        var tenantB = await database.CreateTenantAsync(employeeCount: 0);
        var email = $"{Guid.NewGuid():N}@it.test";
        await using var db = database.CreateSystemContext();
        db.Users.Add(SqlServerDatabase.NewUser(tenantA.TenantId, email));
        await db.SaveChangesAsync();

        db.Users.Add(SqlServerDatabase.NewUser(tenantB.TenantId, email.ToUpperInvariant()));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("EmailIndex", ex.InnerException!.Message, StringComparison.Ordinal);
    }

    private async Task AddOpenShiftAsync(TestTenant tenant)
    {
        await using var db = database.CreateContext(tenant.TenantId);
        var result = await new ShiftRepository(db).AddOpenShiftAsync(
            Shift.Open(tenant.TenantId, tenant.EmployeeId, Zurich.At(2026, 12, 4, 8, 0, 1)), default);
        Assert.Equal(AddShiftResult.Added, result);
    }
}
