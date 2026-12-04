namespace AttendanceManagement.Application.Accounts;

/// <summary>Role names. Roles are additive: an admin who also works shifts has both.</summary>
public static class AppRoles
{
    public const string TenantAdmin = "TenantAdmin";
    public const string Employee = "Employee";
}
