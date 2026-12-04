using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AttendanceManagement.Infrastructure.Persistence.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employees");
        builder.HasKey(e => e.Id);

        // Target of the composite FK from Shifts: a shift can't reference another tenant's employee.
        builder.HasAlternateKey(e => new { e.TenantId, e.Id }).HasName("AK_Employees_TenantId_Id");

        builder.Property(e => e.DisplayName).HasMaxLength(Employee.DisplayNameMaxLength).IsRequired();
        builder.Property(e => e.EmployeeNumber).HasMaxLength(Employee.EmployeeNumberMaxLength);

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_Employees_Tenants");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.UserId })
            .HasPrincipalKey(u => new { u.TenantId, u.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_Employees_Users");

        builder.HasIndex(e => e.UserId).IsUnique().HasDatabaseName("UX_Employees_UserId");

        builder.HasIndex(e => new { e.TenantId, e.EmployeeNumber })
            .IsUnique()
            .HasFilter("[EmployeeNumber] IS NOT NULL")
            .HasDatabaseName("UX_Employees_TenantId_EmployeeNumber");

        builder.HasIndex(e => new { e.TenantId, e.DisplayName }).HasDatabaseName("IX_Employees_TenantId_DisplayName");
    }
}
