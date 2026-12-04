using AttendanceManagement.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AttendanceManagement.Infrastructure.Persistence;

/// <summary>
/// Used only by the <c>dotnet ef</c> tooling (migrations). Uses <c>ConnectionStrings__Attendance</c> if set,
/// otherwise the local docker-compose SQL Server.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AttendanceDbContext>
{
    private const string LocalDevelopmentConnectionString =
        "Server=localhost,1433;Database=AttendanceManagement;User Id=sa;Password=Attendance_Dev_2026!;TrustServerCertificate=True;Encrypt=True";

    public AttendanceDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Attendance") ?? LocalDevelopmentConnectionString;
        var options = new DbContextOptionsBuilder<AttendanceDbContext>().UseSqlServer(connectionString).Options;
        return new AttendanceDbContext(options, new TenantContext());
    }
}
