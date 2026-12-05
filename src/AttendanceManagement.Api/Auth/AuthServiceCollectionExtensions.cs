using AttendanceManagement.Api.Errors;
using AttendanceManagement.Application.Accounts;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace AttendanceManagement.Api.Auth;

internal static class AuthServiceCollectionExtensions
{
    /// <summary>
    /// Cookie authentication with ASP.NET Core Identity (design D8): HttpOnly, SameSite=Strict, sliding 8 h,
    /// 401/403 instead of redirects, security-stamp re-validation every minute, keys shared via the database.
    /// Every endpoint requires an authenticated user unless it opts out.
    /// </summary>
    public static IServiceCollection AddApiAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();

        new IdentityBuilder(typeof(ApplicationUser), typeof(IdentityRole<Guid>), services).AddSignInManager();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(cookie =>
        {
            // __Host- requires HTTPS; local development runs on plain http://localhost.
            cookie.Cookie.Name = environment.IsDevelopment() ? "attendance.auth" : "__Host-attendance";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Strict;
            cookie.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            cookie.ExpireTimeSpan = TimeSpan.FromHours(options.CookieLifetimeHours);
            cookie.SlidingExpiration = true;
            cookie.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context => ApiProblems.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized,
                    "unauthenticated", "Sign-in required."),
                OnRedirectToAccessDenied = context => ApiProblems.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden,
                    "forbidden", "You don't have access to this resource."),
                OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync,
            };
        });
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(options.SecurityStampValidationMinutes));

        services.AddDataProtection()
            .SetApplicationName("AttendanceManagement")
            .PersistKeysToDbContext<AttendanceDbContext>();

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AuthPolicies.Employee, p => p.RequireAuthenticatedUser().RequireClaim(AppClaimTypes.EmployeeId))
            .AddPolicy(AuthPolicies.TenantAdmin, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.TenantAdmin)
                .AddRequirements(new ActiveEmployeeRequirement()));
        services.AddScoped<IAuthorizationHandler, ActiveEmployeeHandler>();

        return services;
    }
}
