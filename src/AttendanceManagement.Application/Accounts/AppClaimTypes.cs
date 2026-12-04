namespace AttendanceManagement.Application.Accounts;

/// <summary>Custom claims issued at sign-in (in addition to the user id and roles).</summary>
public static class AppClaimTypes
{
    /// <summary>The user's tenant. The only source of the request's tenant (see ITenantContext).</summary>
    public const string TenantId = "tenant_id";

    /// <summary>The user's employee record, if any. Required to punch.</summary>
    public const string EmployeeId = "employee_id";
}
