using AttendanceManagement.Application.Attendance;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Infrastructure.Persistence.Repositories;
using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.IntegrationTests.Persistence;

[Collection(SqlServerCollection.Name)]
public class ShiftPersistenceTests(SqlServerDatabase database)
{
    [Theory]
    [InlineData(2026, 12, 4, 8, 1, 1)]  // CET
    [InlineData(2026, 7, 15, 8, 1, 2)]  // CEST
    public async Task Punch_times_round_trip_with_their_Zurich_offset_and_source(int y, int mo, int d, int h, int mi, int offset)
    {
        var tenant = await database.CreateTenantAsync();
        var clockIn = Zurich.At(y, mo, d, h, mi, offset);
        await using (var db = database.CreateContext(tenant.TenantId))
        {
            Assert.Equal(AddShiftResult.Added,
                await new ShiftRepository(db).AddOpenShiftAsync(Shift.Open(tenant.TenantId, tenant.EmployeeId, clockIn), default));
        }

        await using var read = database.CreateContext(tenant.TenantId);
        var shift = await new ShiftRepository(read).FindOpenAsync(tenant.EmployeeId, default);

        Assert.NotNull(shift);
        Assert.Equal(clockIn.Value, shift.ClockInAt);
        Assert.Equal(TimeSpan.FromHours(offset), shift.ClockInAt.Offset);
        Assert.Equal("timeapi.io", shift.ClockInSource);
    }

    [Fact]
    public async Task A_second_open_shift_is_rejected_by_the_database()
    {
        var tenant = await database.CreateTenantAsync();
        await using var db = database.CreateContext(tenant.TenantId);
        var repository = new ShiftRepository(db);

        var first = await repository.AddOpenShiftAsync(Shift.Open(tenant.TenantId, tenant.EmployeeId, Zurich.At(2026, 12, 4, 8, 0, 1)), default);
        var second = await repository.AddOpenShiftAsync(Shift.Open(tenant.TenantId, tenant.EmployeeId, Zurich.At(2026, 12, 4, 8, 5, 1)), default);

        Assert.Equal(AddShiftResult.Added, first);
        Assert.Equal(AddShiftResult.OpenShiftExists, second);
        Assert.Equal(1, await db.Shifts.CountAsync(s => s.EmployeeId == tenant.EmployeeId));
        var open = await repository.FindOpenAsync(tenant.EmployeeId, default); // context still usable
        Assert.Equal(Zurich.At(2026, 12, 4, 8, 0, 1).Value, open!.ClockInAt);
    }

    [Fact]
    public async Task Twenty_parallel_clock_ins_create_exactly_one_open_shift()
    {
        var tenant = await database.CreateTenantAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            await using var db = database.CreateContext(tenant.TenantId);
            var shift = Shift.Open(tenant.TenantId, tenant.EmployeeId, Zurich.At(2026, 12, 4, 8, i, 1));
            return await new ShiftRepository(db).AddOpenShiftAsync(shift, default);
        }));

        Assert.Equal(1, results.Count(r => r == AddShiftResult.Added));
        Assert.Equal(19, results.Count(r => r == AddShiftResult.OpenShiftExists));
        await using var check = database.CreateContext(tenant.TenantId);
        Assert.Equal(1, await check.Shifts.CountAsync(s => s.EmployeeId == tenant.EmployeeId));
    }

    [Fact]
    public async Task Clock_out_is_saved_and_the_shift_is_no_longer_open()
    {
        var tenant = await database.CreateTenantAsync();
        await OpenShiftAsync(tenant, Zurich.At(2026, 12, 4, 8, 0, 1));

        await using (var db = database.CreateContext(tenant.TenantId))
        {
            var repository = new ShiftRepository(db);
            var shift = await repository.FindOpenAsync(tenant.EmployeeId, default);
            Assert.Equal(CloseShiftResult.Closed, shift!.Close(Zurich.At(2026, 12, 4, 16, 30, 1)));
            Assert.Equal(SaveShiftResult.Saved, await repository.SaveClosedShiftAsync(shift, default));
        }

        await using var read = database.CreateContext(tenant.TenantId);
        var repositoryRead = new ShiftRepository(read);
        Assert.Null(await repositoryRead.FindOpenAsync(tenant.EmployeeId, default));
        var latest = await repositoryRead.FindLatestAsync(tenant.EmployeeId, default);
        Assert.Equal(TimeSpan.FromHours(8.5), latest!.Duration);
        Assert.Equal("timeapi.io", latest.ClockOutSource);
    }

    [Fact]
    public async Task Of_two_concurrent_clock_outs_exactly_one_wins()
    {
        var tenant = await database.CreateTenantAsync();
        await OpenShiftAsync(tenant, Zurich.At(2026, 12, 4, 8, 0, 1));

        await using var db1 = database.CreateContext(tenant.TenantId);
        await using var db2 = database.CreateContext(tenant.TenantId);
        var repo1 = new ShiftRepository(db1);
        var repo2 = new ShiftRepository(db2);
        var shift1 = await repo1.FindOpenAsync(tenant.EmployeeId, default);
        var shift2 = await repo2.FindOpenAsync(tenant.EmployeeId, default);
        shift1!.Close(Zurich.At(2026, 12, 4, 16, 0, 1));
        shift2!.Close(Zurich.At(2026, 12, 4, 16, 1, 1));

        var first = await repo1.SaveClosedShiftAsync(shift1, default);
        var second = await repo2.SaveClosedShiftAsync(shift2, default);

        Assert.Equal(SaveShiftResult.Saved, first);
        Assert.Equal(SaveShiftResult.ConcurrencyConflict, second);
        await using var read = database.CreateContext(tenant.TenantId);
        var stored = await new ShiftRepository(read).FindLatestAsync(tenant.EmployeeId, default);
        Assert.Equal(Zurich.At(2026, 12, 4, 16, 0, 1).Value, stored!.ClockOutAt);
    }

    [Fact]
    public async Task Database_rejects_a_clock_out_before_the_clock_in()
    {
        var tenant = await database.CreateTenantAsync();
        var shiftId = await OpenShiftAsync(tenant, Zurich.At(2026, 12, 4, 8, 0, 1));
        await using var db = database.CreateSystemContext();

        var ex = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE Shifts SET ClockOutAt = '2026-12-04T07:00:00+01:00', ClockOutSource = 'x' WHERE Id = {shiftId}"));

        Assert.Equal(547, ex.Number);
        Assert.Contains("CK_Shifts_ClockOutAfterClockIn", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Database_rejects_a_clock_out_without_its_source()
    {
        var tenant = await database.CreateTenantAsync();
        var shiftId = await OpenShiftAsync(tenant, Zurich.At(2026, 12, 4, 8, 0, 1));
        await using var db = database.CreateSystemContext();

        var ex = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE Shifts SET ClockOutAt = '2026-12-04T16:00:00+01:00' WHERE Id = {shiftId}"));

        Assert.Contains("CK_Shifts_ClockOutComplete", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Database_rejects_a_shift_that_points_to_another_tenants_employee()
    {
        var tenantA = await database.CreateTenantAsync();
        var tenantB = await database.CreateTenantAsync();
        await using var db = database.CreateSystemContext();

        var ex = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO Shifts (Id, TenantId, EmployeeId, ClockInAt, ClockInSource)
             VALUES (NEWID(), {tenantA.TenantId}, {tenantB.EmployeeId}, '2026-12-04T08:00:00+01:00', 'x')
             """));

        Assert.Contains("FK_Shifts_Employees", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_returns_shifts_in_the_half_open_range_newest_first_per_employee()
    {
        var tenant = await database.CreateTenantAsync(employeeCount: 2);
        var other = tenant.EmployeeIds[1];
        await CloseAsync(tenant, tenant.EmployeeId, Zurich.At(2026, 12, 1, 8, 0, 1), Zurich.At(2026, 12, 1, 16, 0, 1));
        await CloseAsync(tenant, tenant.EmployeeId, Zurich.At(2026, 12, 2, 8, 0, 1), Zurich.At(2026, 12, 2, 16, 0, 1));
        await CloseAsync(tenant, tenant.EmployeeId, Zurich.At(2026, 12, 3, 8, 0, 1), Zurich.At(2026, 12, 3, 16, 0, 1));
        await CloseAsync(tenant, other, Zurich.At(2026, 12, 2, 9, 0, 1), Zurich.At(2026, 12, 2, 17, 0, 1));
        await using var db = database.CreateContext(tenant.TenantId);
        var repository = new ShiftRepository(db);
        var from = Zurich.At(2026, 12, 2, 0, 0, 1).Value;
        var to = Zurich.At(2026, 12, 3, 8, 0, 1).Value; // exclusive: the 3 Dec 08:00 shift is out

        var forEmployee = await repository.ListAsync(tenant.EmployeeId, from, to, includeOpenFromEarlier: false, default);
        var forTenant = await repository.ListAsync(null, from, to, includeOpenFromEarlier: false, default);

        Assert.Equal([Zurich.At(2026, 12, 2, 8, 0, 1).Value], forEmployee.Select(s => s.ClockInAt));
        Assert.Equal(
            [Zurich.At(2026, 12, 2, 9, 0, 1).Value, Zurich.At(2026, 12, 2, 8, 0, 1).Value],
            forTenant.Select(s => s.ClockInAt));
    }

    [Fact]
    public async Task List_can_include_open_shifts_that_started_before_the_range_but_not_after_it()
    {
        var tenant = await database.CreateTenantAsync(employeeCount: 3);
        await OpenShiftAsync(tenant, Zurich.At(2026, 11, 20, 8, 0, 1), tenant.EmployeeIds[0]); // forgotten clock-out
        await CloseAsync(tenant, tenant.EmployeeIds[1], Zurich.At(2026, 11, 20, 8, 0, 1), Zurich.At(2026, 11, 20, 16, 0, 1));
        await OpenShiftAsync(tenant, Zurich.At(2026, 12, 10, 8, 0, 1), tenant.EmployeeIds[2]); // after the range
        await using var db = database.CreateContext(tenant.TenantId);
        var repository = new ShiftRepository(db);
        var from = Zurich.At(2026, 12, 1, 0, 0, 1).Value;
        var to = Zurich.At(2026, 12, 8, 0, 0, 1).Value;

        var withOpen = await repository.ListAsync(null, from, to, includeOpenFromEarlier: true, default);
        var withoutOpen = await repository.ListAsync(null, from, to, includeOpenFromEarlier: false, default);

        var open = Assert.Single(withOpen);
        Assert.Equal(tenant.EmployeeIds[0], open.EmployeeId);
        Assert.Empty(withoutOpen);
    }

    private async Task<Guid> OpenShiftAsync(TestTenant tenant, AttendanceManagement.Domain.Time.ZurichTimestamp clockIn, Guid? employeeId = null)
    {
        await using var db = database.CreateContext(tenant.TenantId);
        var shift = Shift.Open(tenant.TenantId, employeeId ?? tenant.EmployeeId, clockIn);
        Assert.Equal(AddShiftResult.Added, await new ShiftRepository(db).AddOpenShiftAsync(shift, default));
        return shift.Id;
    }

    private async Task CloseAsync(TestTenant tenant, Guid employeeId,
        AttendanceManagement.Domain.Time.ZurichTimestamp clockIn, AttendanceManagement.Domain.Time.ZurichTimestamp clockOut)
    {
        await OpenShiftAsync(tenant, clockIn, employeeId);
        await using var db = database.CreateContext(tenant.TenantId);
        var repository = new ShiftRepository(db);
        var shift = await repository.FindOpenAsync(employeeId, default);
        shift!.Close(clockOut);
        Assert.Equal(SaveShiftResult.Saved, await repository.SaveClosedShiftAsync(shift, default));
    }
}
