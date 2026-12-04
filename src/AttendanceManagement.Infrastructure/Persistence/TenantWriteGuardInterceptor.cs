using AttendanceManagement.Domain;
using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AttendanceManagement.Infrastructure.Persistence;

/// <summary>
/// Last application-level check before SQL is sent (design section 4, layer 3):
/// tenant-owned rows can only be written for the current tenant, their tenant can't change, nothing
/// tenant-owned is ever deleted (analysis invariant 5), and tenants themselves are written only by the system.
/// The composite foreign keys in the database are the final backstop.
/// </summary>
internal sealed class TenantWriteGuardInterceptor(TenantContext tenantContext) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Guard(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Guard(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Guard(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case ITenantOwned owned:
                    GuardTenantOwned(entry.State, owned, entry.Property(nameof(ITenantOwned.TenantId)).IsModified);
                    break;
                case Tenant when entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                                 && !tenantContext.IsSystemScope:
                    throw new InvalidOperationException("Tenants can only be written by the system.");
            }
        }
    }

    private void GuardTenantOwned(EntityState state, ITenantOwned entity, bool tenantIdModified)
    {
        var type = entity.GetType().Name;

        switch (state)
        {
            case EntityState.Deleted:
                throw new InvalidOperationException($"{type} records are never deleted.");

            case EntityState.Modified when tenantIdModified:
                throw new InvalidOperationException($"The tenant of a {type} can't be changed.");

            case EntityState.Added or EntityState.Modified when !tenantContext.IsSystemScope:
                if (tenantContext.TenantId is not { } current)
                {
                    throw new InvalidOperationException($"Writing a {type} requires a tenant context.");
                }

                if (entity.TenantId != current)
                {
                    throw new InvalidOperationException($"A {type} of another tenant can't be written.");
                }

                break;
        }
    }
}
