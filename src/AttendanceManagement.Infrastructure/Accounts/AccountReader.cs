using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Accounts;

public sealed record AccountProfile(
    Guid UserId,
    string? Email,
    string? DisplayName,
    Guid? EmployeeId,
    IReadOnlyList<string> Roles,
    Guid TenantId,
    string TenantName,
    string TenantTimeZoneId);

/// <summary>Account queries used around sign-in, where no tenant context exists yet.</summary>
public sealed class AccountReader(AttendanceDbContext db, UserManager<ApplicationUser> userManager)
{
    /// <summary>
    /// Whether the user may sign in: the tenant is active and the user's employee record (if any) is active.
    /// Bypasses the tenant filter (allowed sign-in exception), restricted to the user's own tenant.
    /// </summary>
    public async Task<bool> CanSignInAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var tenantActive = await db.Tenants.AnyAsync(t => t.Id == user.TenantId && t.IsActive, cancellationToken);
        var employeeInactive = await db.Employees.IgnoreQueryFilters()
            .AnyAsync(e => e.TenantId == user.TenantId && e.UserId == user.Id && !e.IsActive, cancellationToken);
        return tenantActive && !employeeInactive;
    }

    /// <summary>The signed-in user's profile. Runs inside the user's tenant context (filters apply).</summary>
    public async Task<AccountProfile?> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return null;
        }

        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == user.TenantId, cancellationToken);
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.UserId == user.Id, cancellationToken);
        var roles = (await userManager.GetRolesAsync(user)).Order(StringComparer.Ordinal).ToList();

        return new AccountProfile(user.Id, user.Email, employee?.DisplayName, employee?.Id, roles,
            tenant.Id, tenant.Name, tenant.TimeZoneId);
    }
}
