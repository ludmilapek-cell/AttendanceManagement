using System.Security.Claims;
using AttendanceManagement.Application.Accounts;

namespace AttendanceManagement.Api.Auth;

internal static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("No user id claim."));

    /// <summary>Only call behind the Employee policy, which guarantees the claim.</summary>
    public static Guid GetEmployeeId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(AppClaimTypes.EmployeeId) ?? throw new InvalidOperationException("No employee id claim."));
}
