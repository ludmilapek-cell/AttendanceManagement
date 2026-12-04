using AttendanceManagement.Domain.Attendance;
using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AttendanceManagement.Infrastructure.Persistence.Configurations;

internal sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public const string OpenShiftPerEmployeeIndex = "UX_Shifts_OpenPerEmployee";
    public const string ClockOutAfterClockInCheck = "CK_Shifts_ClockOutAfterClockIn";
    public const string ClockOutCompleteCheck = "CK_Shifts_ClockOutComplete";
    public const string RowVersion = "RowVersion";

    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        builder.ToTable("Shifts", table =>
        {
            table.HasCheckConstraint(ClockOutAfterClockInCheck, "[ClockOutAt] IS NULL OR [ClockOutAt] >= [ClockInAt]");
            table.HasCheckConstraint(ClockOutCompleteCheck,
                "([ClockOutAt] IS NULL AND [ClockOutSource] IS NULL) OR ([ClockOutAt] IS NOT NULL AND [ClockOutSource] IS NOT NULL)");
        });

        builder.HasKey(s => s.Id);

        // datetimeoffset keeps the provider's Zurich offset; SQL Server compares and indexes it by UTC (design D4).
        builder.Property(s => s.ClockInAt).HasColumnType("datetimeoffset(7)");
        builder.Property(s => s.ClockOutAt).HasColumnType("datetimeoffset(7)");
        builder.Property(s => s.ClockInSource).HasMaxLength(ZurichTimestamp.SourceMaxLength).IsUnicode(false).IsRequired();
        builder.Property(s => s.ClockOutSource).HasMaxLength(ZurichTimestamp.SourceMaxLength).IsUnicode(false);

        // Optimistic concurrency for clock-out: UPDATE ... WHERE Id = @id AND RowVersion = @rv.
        builder.Property<byte[]>(RowVersion).IsRowVersion();

        builder.Ignore(s => s.IsOpen);
        builder.Ignore(s => s.Duration);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(s => new { s.TenantId, s.EmployeeId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_Shifts_Employees");

        // At most one open shift per employee (analysis invariant 1).
        builder.HasIndex(s => new { s.TenantId, s.EmployeeId })
            .IsUnique()
            .HasFilter("[ClockOutAt] IS NULL")
            .HasDatabaseName(OpenShiftPerEmployeeIndex);

        builder.HasIndex(s => new { s.TenantId, s.EmployeeId, s.ClockInAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_Shifts_Employee_ClockIn");

        builder.HasIndex(s => new { s.TenantId, s.ClockInAt })
            .IncludeProperties(s => new { s.EmployeeId, s.ClockOutAt })
            .HasDatabaseName("IX_Shifts_Tenant_ClockIn");
    }
}
