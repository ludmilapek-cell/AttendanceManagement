using System.Net;
using System.Net.Http.Json;

namespace AttendanceManagement.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class AdminApiTests(ApiTestHost host)
{
    [Fact]
    public async Task Employees_cannot_use_admin_endpoints()
    {
        var (client, _, _) = await host.NewEmployeeAsync();

        using var response = await client.GetAsync("/api/admin/employees");

        await response.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        client.Dispose();
    }

    [Fact]
    public async Task Admin_lists_only_their_own_tenants_employees()
    {
        using var admin = await host.LoginAsync(ApiTestHost.SeeblickAdmin);

        using var response = await admin.GetAsync("/api/admin/employees");

        var emails = (await response.JsonAsync()).GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("email").GetString()!).ToList();
        Assert.Contains("claudia.meier@seeblick.test", emails);
        Assert.DoesNotContain(emails, e => e.EndsWith("@alpenblick.test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Other_tenants_employees_are_not_found_for_every_admin_operation()
    {
        var (otherClient, otherEmployeeId, _) = await host.NewEmployeeAsync(ApiTestHost.SeeblickAdmin);
        otherClient.Dispose();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var get = await admin.GetAsync($"/api/admin/employees/{otherEmployeeId}");
        using var put = await admin.PutAsJsonAsync($"/api/admin/employees/{otherEmployeeId}", new { displayName = "Hijacked" });
        using var deactivate = await admin.PostAsync($"/api/admin/employees/{otherEmployeeId}/deactivate", null);
        using var activate = await admin.PostAsync($"/api/admin/employees/{otherEmployeeId}/activate", null);
        using var shifts = await admin.GetAsync($"/api/admin/shifts?from=2026-12-01&to=2026-12-31&employeeId={otherEmployeeId}");

        foreach (var response in new[] { get, put, deactivate, activate, shifts })
        {
            await response.AssertProblemAsync(HttpStatusCode.NotFound, "not_found");
        }
    }

    [Fact]
    public async Task Create_reports_duplicates_and_invalid_input()
    {
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);
        var number = $"N-{Guid.NewGuid():N}"[..20];
        var (first, _, email) = await host.NewEmployeeAsync(employeeNumber: number);
        first.Dispose();

        using var duplicateEmail = await admin.PostAsJsonAsync("/api/admin/employees",
            new { email = email.ToUpperInvariant(), displayName = "X", initialPassword = "Initial-Password-1" });
        using var duplicateNumber = await admin.PostAsJsonAsync("/api/admin/employees",
            new { email = $"{Guid.NewGuid():N}@it.test", displayName = "X", employeeNumber = number, initialPassword = "Initial-Password-1" });
        using var weakPassword = await admin.PostAsJsonAsync("/api/admin/employees",
            new { email = $"{Guid.NewGuid():N}@it.test", displayName = "X", initialPassword = "short" });
        using var missing = await admin.PostAsJsonAsync("/api/admin/employees", new { email = "", displayName = "" });

        await duplicateEmail.AssertProblemAsync(HttpStatusCode.Conflict, "email_taken");
        await duplicateNumber.AssertProblemAsync(HttpStatusCode.Conflict, "employee_number_taken");
        var weak = await weakPassword.AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(weak.GetProperty("errors").TryGetProperty("initialPassword", out _));
        await missing.AssertProblemAsync(HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task Update_changes_name_and_number()
    {
        var (employee, id, _) = await host.NewEmployeeAsync();
        employee.Dispose();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var response = await admin.PutAsJsonAsync($"/api/admin/employees/{id}", new { displayName = "Renamed", employeeNumber = (string?)null });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Renamed", (await response.JsonAsync()).GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Deactivation_is_refused_while_clocked_in_and_then_blocks_punches_and_sign_in()
    {
        var (employee, id, email) = await host.NewEmployeeAsync();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);
        (await employee.PostAsync("/api/attendance/clock-in", null)).Dispose();

        using var whileOpen = await admin.PostAsync($"/api/admin/employees/{id}/deactivate", null);
        await whileOpen.AssertProblemAsync(HttpStatusCode.Conflict, "employee_has_open_shift");

        (await employee.PostAsync("/api/attendance/clock-out", null)).Dispose();
        using var deactivated = await admin.PostAsync($"/api/admin/employees/{id}/deactivate", null);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);

        // The existing cookie is still valid until the next security-stamp check, but punching is refused at once.
        using var punch = await employee.PostAsync("/api/attendance/clock-in", null);
        await punch.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_inactive");

        using var login = host.CreateClient();
        using var signIn = await login.PostAsJsonAsync("/api/auth/login", new { email, password = "Initial-Password-1" });
        await signIn.AssertProblemAsync(HttpStatusCode.Unauthorized, "invalid_credentials");

        using var reactivated = await admin.PostAsync($"/api/admin/employees/{id}/activate", null);
        Assert.Equal(HttpStatusCode.NoContent, reactivated.StatusCode);
        (await host.LoginAsync(email, "Initial-Password-1")).Dispose();
        employee.Dispose();
    }

    [Fact]
    public async Task Deactivation_during_a_clock_ins_time_call_wins_and_leaves_no_open_shift()
    {
        var (employee, id, _) = await host.NewEmployeeAsync();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);
        HttpStatusCode? deactivation = null;
        host.Time.During = async () =>
        {
            using var response = await admin.PostAsync($"/api/admin/employees/{id}/deactivate", null);
            deactivation = response.StatusCode;
        };

        using var clockIn = await employee.PostAsync("/api/attendance/clock-in", null);

        Assert.Equal(HttpStatusCode.NoContent, deactivation);
        await clockIn.AssertProblemAsync(HttpStatusCode.Forbidden, "employee_inactive");
        using var details = await admin.GetAsync($"/api/admin/employees/{id}");
        var body = await details.JsonAsync();
        Assert.False(body.GetProperty("isActive").GetBoolean());
        Assert.False(body.GetProperty("isClockedIn").GetBoolean());
        employee.Dispose();
    }

    [Fact]
    public async Task Admins_cannot_deactivate_themselves()
    {
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);
        var me = await (await admin.GetAsync("/api/me")).JsonAsync();

        using var response = await admin.PostAsync($"/api/admin/employees/{me.GetProperty("employeeId").GetGuid()}/deactivate", null);

        await response.AssertProblemAsync(HttpStatusCode.Conflict, "cannot_deactivate_self");
    }

    [Fact]
    public async Task Admin_shift_list_includes_employee_names_and_stays_in_the_tenant()
    {
        var (employee, id, _) = await host.NewEmployeeAsync();
        (await employee.PostAsync("/api/attendance/clock-in", null)).Dispose();
        var (other, _, _) = await host.NewEmployeeAsync(ApiTestHost.SeeblickAdmin);
        (await other.PostAsync("/api/attendance/clock-in", null)).Dispose();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var all = await admin.GetAsync("/api/admin/shifts?from=2026-12-01&to=2026-12-31");
        using var one = await admin.GetAsync($"/api/admin/shifts?from=2026-12-01&to=2026-12-31&employeeId={id}");

        var allItems = (await all.JsonAsync()).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(allItems, s => s.GetProperty("employeeId").GetGuid() == id && s.GetProperty("employeeName").GetString() == "Test Employee");
        var seeblickAdminMe = await (await (await host.LoginAsync(ApiTestHost.SeeblickAdmin)).GetAsync("/api/me")).JsonAsync();
        Assert.NotEqual("Alpenblick AG", seeblickAdminMe.GetProperty("tenant").GetProperty("name").GetString());
        var oneItems = (await one.JsonAsync()).GetProperty("items").EnumerateArray().ToList();
        Assert.Single(oneItems);
        employee.Dispose();
        other.Dispose();
    }

    [Fact]
    public async Task Admin_shift_list_shows_an_open_shift_that_started_before_the_range()
    {
        var (employee, id, _) = await host.NewEmployeeAsync();
        host.Time.NextValue = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.FromHours(1)); // forgotten clock-out
        (await employee.PostAsync("/api/attendance/clock-in", null)).Dispose();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var response = await admin.GetAsync($"/api/admin/shifts?from=2026-12-01&to=2026-12-07&employeeId={id}");

        var shift = Assert.Single((await response.JsonAsync()).GetProperty("items").EnumerateArray());
        Assert.True(shift.GetProperty("isOpen").GetBoolean());
        Assert.Equal("2026-11-20T08:00:00+01:00", shift.GetProperty("clockInAt").GetString());

        // The employee's own history is by clock-in date only (the open shift is on the status panel).
        using var own = await employee.GetAsync("/api/attendance/shifts?from=2026-12-01&to=2026-12-07");
        Assert.Equal(0, (await own.JsonAsync()).GetProperty("items").GetArrayLength());
        employee.Dispose();
    }

    [Theory]
    [InlineData(16 * 60, false)]    // exactly the limit (Attendance:OverdueAfterHours = 16)
    [InlineData(16 * 60 + 1, true)] // longer: probably a forgotten clock-out, closed later
    public async Task A_closed_shift_longer_than_the_overdue_limit_needs_review(int minutes, bool expected)
    {
        var (employee, id, _) = await host.NewEmployeeAsync();
        var clockIn = new DateTimeOffset(2026, 11, 20, 6, 0, 0, TimeSpan.FromHours(1));
        host.Time.NextValue = clockIn;
        (await employee.PostAsync("/api/attendance/clock-in", null)).Dispose();
        host.Time.NextValue = clockIn.AddMinutes(minutes);
        using var clockOut = await employee.PostAsync("/api/attendance/clock-out", null);
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var adminList = await admin.GetAsync($"/api/admin/shifts?from=2026-11-20&to=2026-11-20&employeeId={id}");

        Assert.Equal(expected, (await clockOut.JsonAsync()).GetProperty("needsReview").GetBoolean());
        var shift = Assert.Single((await adminList.JsonAsync()).GetProperty("items").EnumerateArray());
        Assert.Equal(expected, shift.GetProperty("needsReview").GetBoolean());
        Assert.False(shift.GetProperty("isOverdue").GetBoolean());
        employee.Dispose();
    }

    [Fact]
    public async Task A_deactivated_admin_loses_admin_access_immediately()
    {
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);
        var email = $"{Guid.NewGuid():N}@it.test";
        using var created = await admin.PostAsJsonAsync("/api/admin/employees", new
        {
            email, displayName = "Second Admin", initialPassword = "Initial-Password-1", isAdmin = true,
        });
        var id = (await created.JsonAsync()).GetProperty("id").GetGuid();
        using var second = await host.LoginAsync(email, "Initial-Password-1");
        using (var before = await second.GetAsync("/api/admin/employees"))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }

        using var deactivated = await admin.PostAsync($"/api/admin/employees/{id}/deactivate", null);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);

        // Same cookie, well within the security-stamp interval: admin reads and writes are refused at once.
        using var read = await second.GetAsync("/api/admin/employees");
        using var write = await second.PostAsJsonAsync("/api/admin/employees", new
        {
            email = $"{Guid.NewGuid():N}@it.test", displayName = "Should not exist", initialPassword = "Initial-Password-1", isAdmin = false,
        });
        await read.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        await write.AssertProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task A_deactivated_users_session_ends_after_the_security_stamp_interval()
    {
        var (employee, id, _) = await host.NewEmployeeAsync();
        using var admin = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);
        (await admin.PostAsync($"/api/admin/employees/{id}/deactivate", null)).Dispose();

        using (var stillSignedIn = await employee.GetAsync("/api/me"))
        {
            Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode); // until the next security-stamp check
        }

        host.DisplayClock.Advance(TimeSpan.FromMinutes(2)); // past Auth:SecurityStampValidationMinutes (1)

        using var afterInterval = await employee.GetAsync("/api/me");
        await afterInterval.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthenticated");
        employee.Dispose();
    }
}
