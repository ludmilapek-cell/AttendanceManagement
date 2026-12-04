using System.Net;
using AttendanceManagement.IntegrationTests.Infrastructure;

namespace AttendanceManagement.IntegrationTests;

public class ApiHostSmokeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Api_host_starts_and_handles_requests()
    {
        using var client = factory.CreateClient();

        using var anonymous = await client.GetAsync("/api/this-route-does-not-exist");
        using var live = await client.GetAsync("/health/live");

        // The fallback policy protects everything by default, unknown API routes included.
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }
}
