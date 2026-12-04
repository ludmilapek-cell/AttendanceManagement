using AttendanceManagement.Api.Errors;
using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Infrastructure.Tenancy;

namespace AttendanceManagement.Api.Auth;

/// <summary>
/// Sets the request's tenant from the authenticated user's <c>tenant_id</c> claim, the only allowed source
/// (never route, query, body or headers). An authenticated user without the claim is refused.
/// </summary>
internal sealed class TenantContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, TenantContext tenantContext)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            if (!Guid.TryParse(context.User.FindFirst(AppClaimTypes.TenantId)?.Value, out var tenantId))
            {
                await ApiProblems.WriteAsync(context, StatusCodes.Status403Forbidden, "tenant_missing", "The account has no tenant.");
                return;
            }

            tenantContext.SetTenant(tenantId);
        }

        await next(context);
    }
}
