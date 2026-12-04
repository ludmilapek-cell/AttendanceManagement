using System.Net;
using AttendanceManagement.IntegrationTests.Infrastructure;

namespace AttendanceManagement.IntegrationTests;

public class ApiHostSmokeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Api_host_starts_and_handles_requests()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/this-route-does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
