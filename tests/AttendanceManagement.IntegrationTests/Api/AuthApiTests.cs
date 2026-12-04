using System.Net;
using System.Net.Http.Json;
using AttendanceManagement.Infrastructure.Persistence;

namespace AttendanceManagement.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class AuthApiTests(ApiTestHost host)
{
    [Fact]
    public async Task Login_sets_a_cookie_and_me_returns_the_tenant_roles_and_employee()
    {
        using var client = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var me = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.JsonAsync();
        Assert.Equal(ApiTestHost.AlpenblickAdmin, body.GetProperty("email").GetString());
        Assert.Equal("Andrea Admin", body.GetProperty("displayName").GetString());
        Assert.Equal(["Employee", "TenantAdmin"], body.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal("Alpenblick AG", body.GetProperty("tenant").GetProperty("name").GetString());
        Assert.Equal("Europe/Zurich", body.GetProperty("tenant").GetProperty("timeZoneId").GetString());
        Assert.NotEqual(Guid.Empty, body.GetProperty("employeeId").GetGuid());
    }

    [Theory]
    [InlineData(ApiTestHost.AlpenblickAdmin, "wrong-password-123")]
    [InlineData("nobody@nowhere.test", DevDataSeeder.DemoPassword)]
    public async Task Wrong_password_and_unknown_email_get_the_same_401(string email, string password)
    {
        using var client = host.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Fact]
    public async Task Five_failed_logins_lock_the_account_even_for_the_right_password()
    {
        var (_, _, email) = await host.NewEmployeeAsync();
        using var client = host.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            using var failed = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "wrong-password-123" });
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Initial-Password-1" });

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Theory]
    [InlineData("/api/me")]
    [InlineData("/api/attendance/status")]
    [InlineData("/api/admin/employees")]
    public async Task Anonymous_requests_get_401_not_a_redirect(string path)
    {
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthenticated");
    }

    [Fact]
    public async Task State_changing_requests_without_the_csrf_header_are_rejected()
    {
        var (client, _, _) = await host.NewEmployeeAsync();
        client.DefaultRequestHeaders.Remove("X-Requested-With");
        var callsBefore = host.Time.Calls;

        using var response = await client.PostAsync("/api/attendance/clock-in", null);

        await response.AssertProblemAsync(HttpStatusCode.BadRequest, "csrf_header_missing");
        Assert.Equal(callsBefore, host.Time.Calls);
        client.Dispose();
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        using var client = await host.LoginAsync(ApiTestHost.AlpenblickAdmin);

        using var logout = await client.PostAsync("/api/auth/logout", null);
        using var me = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_are_anonymous_and_healthy(string path)
    {
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
