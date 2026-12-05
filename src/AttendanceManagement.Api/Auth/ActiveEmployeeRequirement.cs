using System.Security.Claims;
using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Application.Employees;
using Microsoft.AspNetCore.Authorization;

namespace AttendanceManagement.Api.Auth;

/// <summary>
/// The signed-in user's employee record is still active, read from the database on every request. Used by the
/// TenantAdmin policy, so a deactivated admin loses admin access at once instead of at the next security-stamp
/// check (up to 1 minute). Punches re-check <c>IsActive</c> in the use case instead (403 employee_inactive).
/// </summary>
internal sealed class ActiveEmployeeRequirement : IAuthorizationRequirement;

internal sealed class ActiveEmployeeHandler(IEmployeeRepository employees) : AuthorizationHandler<ActiveEmployeeRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ActiveEmployeeRequirement requirement)
    {
        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;

        // The read is tenant-filtered: TenantContextMiddleware runs before authorization.
        if (Guid.TryParse(context.User.FindFirstValue(AppClaimTypes.EmployeeId), out var employeeId) &&
            await employees.IsActiveAsync(employeeId, cancellationToken))
        {
            context.Succeed(requirement);
        }
    }
}
