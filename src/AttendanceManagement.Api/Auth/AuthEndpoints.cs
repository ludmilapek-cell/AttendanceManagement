using AttendanceManagement.Api.Errors;
using AttendanceManagement.Api.Infrastructure;
using AttendanceManagement.Infrastructure.Accounts;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.AspNetCore.Identity;

namespace AttendanceManagement.Api.Auth;

internal static class AuthEndpoints
{
    public const string LoginRateLimitPolicy = "login";

    public sealed record LoginRequest(string? Email, string? Password);

    public sealed record TenantDto(Guid Id, string Name, string TimeZoneId);

    public sealed record MeResponse(Guid UserId, string? Email, string? DisplayName, IReadOnlyList<string> Roles, Guid? EmployeeId, TenantDto Tenant);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimitPolicy);
        auth.MapPost("/logout", async (SignInManager<ApplicationUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return TypedResults.NoContent();
        }).AllowAnonymous();

        app.MapGet("/api/me", async (HttpContext http, AccountReader accounts, CancellationToken ct) =>
            await accounts.GetProfileAsync(http.User.GetUserId(), ct) is { } p
                ? Results.Ok(new MeResponse(p.UserId, p.Email, p.DisplayName, p.Roles, p.EmployeeId,
                    new TenantDto(p.TenantId, p.TenantName, p.TenantTimeZoneId)))
                : ApiProblems.Problem(StatusCodes.Status401Unauthorized, "unauthenticated", "Sign-in required."));
    }

    /// <summary>
    /// Unknown email, wrong password, locked-out account and inactive employee/tenant all return the same 401,
    /// so the response doesn't reveal which accounts exist.
    /// </summary>
    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn,
        AccountReader accounts,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return ApiProblems.Validation(new Dictionary<string, string[]>
            {
                ["credentials"] = ["Email and password are required."],
            });
        }

        var logger = loggerFactory.CreateLogger("AttendanceManagement.Api.Auth");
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
}
