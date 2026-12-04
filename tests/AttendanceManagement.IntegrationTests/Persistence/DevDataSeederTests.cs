using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AttendanceManagement.IntegrationTests.Persistence;

/// <summary>Uses its own empty database, because the seeder only runs when there are no tenants yet.</summary>
public sealed class DevDataSeederTests : IAsyncLifetime
{
    private readonly SqlServerDatabase _database = new();
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Attendance"] = _database.ConnectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddPersistence(configuration);
        _services = services.BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Seeds_two_tenants_with_working_logins_once()
    {
        await SeedAsync();
        await SeedAsync(); // idempotent

        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        Assert.Equal(2, await db.Tenants.CountAsync());
        Assert.Equal(6, await db.Employees.IgnoreQueryFilters().CountAsync());
        Assert.Empty(await db.Shifts.IgnoreQueryFilters().ToListAsync()); // never fabricate punch times

        var admin = await users.FindByEmailAsync("admin@alpenblick.test");
        Assert.NotNull(admin);
        Assert.True(await users.CheckPasswordAsync(admin, DevDataSeeder.DemoPassword));
        Assert.True(await users.IsInRoleAsync(admin, AppRoles.TenantAdmin));
        Assert.True(await users.IsInRoleAsync(admin, AppRoles.Employee));

        var employee = await users.FindByEmailAsync("claudia.meier@seeblick.test");
        Assert.NotNull(employee);
        Assert.False(await users.IsInRoleAsync(employee, AppRoles.TenantAdmin));
        Assert.NotEqual(admin.TenantId, employee.TenantId);
    }

    private async Task SeedAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        await DevDataSeeder.SeedAsync(scope.ServiceProvider);
    }
}
