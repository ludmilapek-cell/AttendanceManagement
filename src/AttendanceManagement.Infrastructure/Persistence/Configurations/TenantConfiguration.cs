using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Domain.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AttendanceManagement.Infrastructure.Persistence.Configurations;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("Tenants");
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Name).HasMaxLength(Tenant.NameMaxLength).IsRequired();
        builder.Property(t => t.TimeZoneId)
            .HasMaxLength(Tenant.TimeZoneIdMaxLength)
            .IsUnicode(false)
            .IsRequired()
            .HasDefaultValue(ZurichTimeZone.Id);

        // Metadata only, never a punch time and never read by payroll (design D5).
        builder.Property<DateTimeOffset>("CreatedAt").HasDefaultValueSql("SYSDATETIMEOFFSET()").ValueGeneratedOnAdd();
    }
}
