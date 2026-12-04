using System.Security.Claims;
using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.Infrastructure.Accounts;

/// <summary>
/// Adds <c>tenant_id</c> and <c>employee_id</c> to the sign-in cookie, next to the user id and roles.
/// Also runs when the security stamp is re-validated, so claims stay current.
/// </summary>
internal sealed class AppClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<IdentityOptions> options,
    AttendanceDbContext db)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<Guid>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AppClaimTypes.TenantId, user.TenantId.ToString()));

        // Sign-in happens before any tenant is known, so the tenant filter is bypassed here (allowed exception,
        // CLAUDE.md); the lookup is restricted to the user's own tenant explicitly.
        var employeeId = await db.Employees.IgnoreQueryFilters()
            .Where(e => e.TenantId == user.TenantId && e.UserId == user.Id)
            .Select(e => (Guid?)e.Id)
            .SingleOrDefaultAsync();
        if (employeeId is { } id)
        {
            identity.AddClaim(new Claim(AppClaimTypes.EmployeeId, id.ToString()));
        }

        return identity;
    }
}
