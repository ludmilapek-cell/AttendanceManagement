namespace AttendanceManagement.Application.Tenancy;

/// <summary>
/// The tenant of the current request. Set only from the authenticated user's <c>tenant_id</c> claim,
/// never from the route, query, body or headers. Null when there is no authenticated tenant user.
/// </summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}
