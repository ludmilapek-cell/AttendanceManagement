using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AttendanceManagement.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real API in-process. Never migrates or seeds the developer's database: tests that need SQL Server
/// use their own throw-away database (<see cref="SqlServerDatabase"/>).
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("Database:SeedDemoData", "false");
    }
}
