namespace AttendanceManagement.Api.Auth;

public static class AuthPolicies
{
    /// <summary>The user has an employee record (employee_id claim): may punch and see own shifts.</summary>
    public const string Employee = "Employee";

    /// <summary>The user administers their tenant.</summary>
    public const string TenantAdmin = "TenantAdmin";
}
