using AttendanceManagement.Api.Errors;
using AttendanceManagement.Api.Infrastructure;
using AttendanceManagement.Infrastructure.Accounts;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AttendanceManagement.Api.Auth;

/// <summary>Sign-in, sign-out and the signed-in user's profile. Authentication is an HttpOnly cookie (design D8).</summary>
[ApiController]
[Route("api")]
public sealed class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    AccountReader accounts,
    ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>
    /// Unknown email, wrong password, locked-out account and inactive employee/tenant all return the same 401,
    /// so the response doesn't reveal which accounts exist.
    /// </summary>
    [HttpPost("auth/login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return ApiProblems.Validation(new Dictionary<string, string[]>
            {
                ["credentials"] = ["Email and password are required."],
            });
        }

        var invalid = ApiProblems.Problem(StatusCodes.Status401Unauthorized, "invalid_credentials", "Invalid email or password.");

        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return invalid;
        }

        var check = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            ApiLog.SignInLockedOut(logger, user.Id);
            return invalid;
        }

        if (!check.Succeeded)
        {
            return invalid;
        }

        if (!await accounts.CanSignInAsync(user, cancellationToken))
        {
            ApiLog.SignInInactive(logger, user.Id);
            return invalid;
        }

        await signIn.SignInAsync(user, isPersistent: false);
        ApiLog.SignedIn(logger, user.Id);
        return TypedResults.NoContent();
    }

    [HttpPost("auth/logout")]
    [AllowAnonymous]
    public async Task<IResult> LogoutAsync()
    {
        await signIn.SignOutAsync();
        return TypedResults.NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IResult> MeAsync(CancellationToken cancellationToken) =>
        await accounts.GetProfileAsync(User.GetUserId(), cancellationToken) is { } p
            ? TypedResults.Ok(new MeResponse(p.UserId, p.Email, p.DisplayName, p.Roles, p.EmployeeId,
                new TenantDto(p.TenantId, p.TenantName, p.TenantTimeZoneId)))
            : ApiProblems.Problem(StatusCodes.Status401Unauthorized, "unauthenticated", "Sign-in required.");
}
