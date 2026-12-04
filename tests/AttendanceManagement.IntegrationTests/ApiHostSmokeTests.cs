using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AttendanceManagement.IntegrationTests;

public class ApiHostSmokeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Api_host_starts_and_handles_requests()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/this-route-does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
