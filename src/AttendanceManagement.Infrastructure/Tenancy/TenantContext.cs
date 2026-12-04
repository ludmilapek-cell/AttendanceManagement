using AttendanceManagement.Application.Tenancy;

namespace AttendanceManagement.Infrastructure.Tenancy;

/// <summary>
/// Per-request (scoped) tenant context. The Api sets the tenant once from the authenticated <c>tenant_id</c> claim.
/// A "system" scope, used only by database initialization and seeding, may write data of any tenant.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    /// <summary>True only inside <see cref="BeginSystemScope"/> (initialization and seeding).</summary>
    public bool IsSystemScope { get; private set; }

    /// <summary>Sets the tenant of this request. It can't be changed once set.</summary>
    public void SetTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A tenant id is required.", nameof(tenantId));
        }

        if (TenantId is { } current && current != tenantId)
        {
            throw new InvalidOperationException("The tenant of a request can't be changed once set.");
        }

        TenantId = tenantId;
    }

    /// <summary>Allows writing data of any tenant until disposed. Only for initialization and seeding.</summary>
    internal IDisposable BeginSystemScope()
    {
        IsSystemScope = true;
        return new SystemScope(this);
    }

    private sealed class SystemScope(TenantContext owner) : IDisposable
    {
        public void Dispose() => owner.IsSystemScope = false;
    }
}
