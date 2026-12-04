using System.Globalization;
using System.Threading.RateLimiting;
using AttendanceManagement.Api.Attendance;
using AttendanceManagement.Api.Auth;
using AttendanceManagement.Api.Errors;
using Microsoft.AspNetCore.RateLimiting;

namespace AttendanceManagement.Api.Infrastructure;

public sealed class RateLimitOptions
{
    public int PermitLimit { get; set; }

    public int WindowSeconds { get; set; } = 60;
}

internal static class RateLimitingSetup
{
    /// <summary>
    /// Fixed-window limits (configurable under RateLimiting:Punch and RateLimiting:Login): punches per user,
    /// sign-in attempts per client IP. Rejections are 429 ProblemDetails with Retry-After.
    /// </summary>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var punch = configuration.GetSection("RateLimiting:Punch").Get<RateLimitOptions>() ?? new RateLimitOptions { PermitLimit = 10 };
        var login = configuration.GetSection("RateLimiting:Login").Get<RateLimitOptions>() ?? new RateLimitOptions { PermitLimit = 5 };

        services.AddRateLimiter(options =>
        {
            options.AddPolicy(AttendanceEndpoints.PunchRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.User.Identity?.IsAuthenticated == true ? http.User.GetUserId().ToString() : "anonymous",
                _ => FixedWindow(punch)));

            options.AddPolicy(AuthEndpoints.LoginRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => FixedWindow(login)));

            options.OnRejected = async (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                await ApiProblems.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, "rate_limited",
                    "Too many requests. Please wait a moment and try again.");
            };
        });

        return services;
    }

    private static FixedWindowRateLimiterOptions FixedWindow(RateLimitOptions options) => new()
    {
        PermitLimit = Math.Max(1, options.PermitLimit),
        Window = TimeSpan.FromSeconds(Math.Max(1, options.WindowSeconds)),
        QueueLimit = 0,
    };
}
