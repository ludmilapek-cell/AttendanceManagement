namespace AttendanceManagement.Api.Auth;

/// <summary>Bound from the "Auth" section.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public double CookieLifetimeHours { get; set; } = 8;

    /// <summary>How often the cookie is re-checked against the user's security stamp (deactivation, role changes).</summary>
    public double SecurityStampValidationMinutes { get; set; } = 1;
}
