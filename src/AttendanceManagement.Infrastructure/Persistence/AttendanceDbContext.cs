using AttendanceManagement.Application.Tenancy;
using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Persistence;

/// <summary>
/// The single database of the system (shared schema, <c>TenantId</c> column per row; design D7).
/// Tenant-owned entities have a global query filter on the current tenant. Without a tenant, the filter matches
/// nothing, so a missing tenant fails closed.
/// </summary>
public sealed class AttendanceDbContext(DbContextOptions<AttendanceDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    /// <summary>ASP.NET Core Data Protection keys (auth cookies), shared by all API instances.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<Employee> Employees => Set<Employee>();

    public DbSet<Shift> Shifts => Set<Shift>();

    /// <summary>Evaluated per query by EF Core. Guid.Empty never matches a real tenant.</summary>
    private Guid CurrentTenantId => tenantContext.TenantId ?? Guid.Empty;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AttendanceDbContext).Assembly);

        builder.Entity<Employee>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
        builder.Entity<Shift>().HasQueryFilter(s => s.TenantId == CurrentTenantId);
    }
}
