namespace AttendanceManagement.Api.Infrastructure;

/// <summary>Names of the rate-limit policies (configured in <see cref="RateLimitingSetup"/>).</summary>
public static class RateLimitPolicies
{
    /// <summary>Punches per signed-in user.</summary>
    public const string Punch = "punch";

    /// <summary>Sign-in attempts per client IP.</summary>
    public const string Login = "login";
}
