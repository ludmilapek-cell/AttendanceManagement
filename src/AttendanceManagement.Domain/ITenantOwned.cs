namespace AttendanceManagement.Domain;

/// <summary>An entity that belongs to exactly one tenant. Persistence filters and guards it by <see cref="TenantId"/>.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; }
}
