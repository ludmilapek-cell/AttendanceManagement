using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AttendanceManagement.Application.Time;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace AttendanceManagement.IntegrationTests.Api;

/// <summary>
/// The real API on a throw-away SQL Server database (migrated and seeded with the demo tenants at startup),
/// with a fake external time source and a fake display clock. Shared by the "Api" collection, whose tests run
/// sequentially and create their own employees to stay independent.
/// </summary>
public sealed class ApiTestHost : IAsyncLifetime
{
    public const string AlpenblickAdmin = "admin@alpenblick.test";
    public const string SeeblickAdmin = "admin@seeblick.test";

    private readonly SqlServerDatabase _database = new();

    public FakeZurichTimeSource Time { get; } = new();

    /// <summary>The display-only clock (isOverdue). Starts at 2026-12-04 12:00 UTC.</summary>
    public FakeTimeProvider DisplayClock { get; } = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{PersistenceServiceCollectionExtensions.ConnectionStringName}", _database.ConnectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("Database:SeedDemoData", "true");
            builder.UseSetting("RateLimiting:Punch:PermitLimit", "1000");
            builder.UseSetting("RateLimiting:Login:PermitLimit", "1000");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IZurichTimeSource>();
                services.AddSingleton<IZurichTimeSource>(Time);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(DisplayClock);
            });
        });
        _ = Factory.Server; // start the host (migrates and seeds)
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    /// <summary>A browser-like client: keeps cookies and sends the CSRF header.</summary>
    public HttpClient CreateClient(WebApplicationFactory<Program>? factory = null)
    {
        var client = (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        return client;
    }

    public async Task<HttpClient> LoginAsync(string email, string password = DevDataSeeder.DemoPassword, WebApplicationFactory<Program>? factory = null)
    {
        var client = CreateClient(factory);
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    /// <summary>Creates a fresh employee in the admin's tenant and returns a signed-in client for them.</summary>
    public async Task<(HttpClient Client, Guid EmployeeId, string Email)> NewEmployeeAsync(
        string adminEmail = AlpenblickAdmin, string? employeeNumber = null)
    {
        using var admin = await LoginAsync(adminEmail);
        var email = $"{Guid.NewGuid():N}@it.test";
        using var created = await admin.PostAsJsonAsync("/api/admin/employees", new
        {
            email,
            displayName = "Test Employee",
            employeeNumber,
            initialPassword = "Initial-Password-1",
            isAdmin = false,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        return (await LoginAsync(email, "Initial-Password-1"), id, email);
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiTestHost>
{
    public const string Name = "Api";
}

internal static class HttpResponseExtensions
{
    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>Asserts the status and the ProblemDetails <c>code</c>, and returns the body.</summary>
    public static async Task<JsonElement> AssertProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.JsonAsync();
        Assert.Equal(code, body.GetProperty("code").GetString());
        return body;
    }
}

