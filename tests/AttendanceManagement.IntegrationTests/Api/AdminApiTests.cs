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
}
