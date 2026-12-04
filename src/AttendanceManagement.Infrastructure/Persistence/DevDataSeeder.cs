using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using AttendanceManagement.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AttendanceManagement.Infrastructure.Persistence;

/// <summary>
/// Demo data for local development: two tenants, each with an admin (who also works shifts) and two employees.
/// No shifts are seeded, because every punch time must come from the external time API.
/// </summary>
public static class DevDataSeeder
{
    /// <summary>Development-only password of every demo user. Documented in the README.</summary>
    public const string DemoPassword = "Demo-Password-2026";

    private sealed record DemoUser(string Email, string DisplayName, string EmployeeNumber, bool IsAdmin);

    private sealed record DemoTenant(string Name, DemoUser[] Users);

    private static readonly DemoTenant[] DemoTenants =
    [
        new("Alpenblick AG",
        [
            new("admin@alpenblick.test", "Andrea Admin", "A-000", IsAdmin: true),
            new("anna.muster@alpenblick.test", "Anna Muster", "A-001", IsAdmin: false),
            new("beat.keller@alpenblick.test", "Beat Keller", "A-002", IsAdmin: false),
        ]),
        new("Seeblick GmbH",
        [
            new("admin@seeblick.test", "Sandro Admin", "S-000", IsAdmin: true),
            new("claudia.meier@seeblick.test", "Claudia Meier", "S-001", IsAdmin: false),
            new("daniel.weber@seeblick.test", "Daniel Weber", "S-002", IsAdmin: false),
        ]),
    ];

    /// <summary>Seeds only if there are no tenants yet. Runs in one transaction, so it's all or nothing.</summary>
    public static async Task SeedAsync(IServiceProvider scopedServices, CancellationToken cancellationToken = default)
    {
        var db = scopedServices.GetRequiredService<AttendanceDbContext>();
        var tenantContext = scopedServices.GetRequiredService<TenantContext>();
        var users = scopedServices.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scopedServices.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var logger = scopedServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DevDataSeeder).FullName!);

        if (await db.Tenants.AnyAsync(cancellationToken))
        {
            return;
        }

        using var system = tenantContext.BeginSystemScope();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        foreach (var role in new[] { AppRoles.TenantAdmin, AppRoles.Employee })
        {
            if (!await roles.RoleExistsAsync(role))
            {
                Ensure(await roles.CreateAsync(new IdentityRole<Guid>(role)), $"create role {role}");
            }
        }

        foreach (var demoTenant in DemoTenants)
        {
            var tenant = Tenant.Create(demoTenant.Name);
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var demoUser in demoTenant.Users)
            {
                var user = new ApplicationUser
                {
                    TenantId = tenant.Id,
                    UserName = demoUser.Email,
                    Email = demoUser.Email,
                    EmailConfirmed = true,
                };
                Ensure(await users.CreateAsync(user, DemoPassword), $"create user {demoUser.Email}");
                Ensure(await users.AddToRoleAsync(user, AppRoles.Employee), "assign Employee role");
                if (demoUser.IsAdmin)
                {
                    Ensure(await users.AddToRoleAsync(user, AppRoles.TenantAdmin), "assign TenantAdmin role");
                }

                db.Employees.Add(Employee.Create(tenant.Id, user.Id, demoUser.DisplayName, demoUser.EmployeeNumber));
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Seeded {TenantCount} demo tenants", DemoTenants.Length);
    }

    private static void Ensure(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Seeding failed to {action}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }
}
