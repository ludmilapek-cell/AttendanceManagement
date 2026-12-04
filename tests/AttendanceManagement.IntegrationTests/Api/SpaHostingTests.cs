using System.Net;

namespace AttendanceManagement.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class SpaHostingTests(ApiTestHost host)
{
    [Theory]
    [InlineData("/api/does-not-exist")]
    [InlineData("/api")]
    [InlineData("/health/unknown")]
    public async Task Unknown_api_routes_are_not_answered_with_the_spa(string path)
    {
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, "unauthenticated");
    }

    [Fact]
    public async Task Client_side_routes_are_public_and_never_problem_responses()
    {
        using var client = host.CreateClient();

        // 200 with index.html once `npm run build` has filled wwwroot, 404 before that; never 401.
        using var response = await client.GetAsync("/admin/employees");

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
    }

    [Fact]
    public async Task File_paths_are_never_answered_with_index_html()
    {
        using var client = host.CreateClient();

        // Requests for files must reach the static-file middleware; the SPA fallback is for client routes only.
        using var response = await client.GetAsync("/assets/does-not-exist.js");

        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Responses_carry_baseline_security_headers()
    {
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }
}
