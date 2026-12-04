using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AttendanceManagement.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(u => u.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AspNetUsers_Tenants");

        // Target of the composite FK from Employees: an employee and its login must be in the same tenant.
        builder.HasAlternateKey(u => new { u.TenantId, u.Id }).HasName("AK_AspNetUsers_TenantId_Id");

        // Identity only checks email uniqueness in code (RequireUniqueEmail). Enforce it in the database too,
        // so two concurrent "create employee" requests can't both succeed.
        builder.HasIndex(u => u.NormalizedEmail)
            .IsUnique()
            .HasFilter("[NormalizedEmail] IS NOT NULL")
            .HasDatabaseName("EmailIndex");
    }
}
