using AttendanceManagement.Domain.Employees;
using AttendanceManagement.Domain.Tenancy;
using AttendanceManagement.Infrastructure.Persistence;
using AttendanceManagement.Infrastructure.Persistence.Identity;
using AttendanceManagement.Infrastructure.Tenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.IntegrationTests.Infrastructure;

/// <summary>
/// A throw-away SQL Server database for one test run, created with the real EF Core migrations and dropped at the
/// end. Server: <c>ATTENDANCE_TEST_SQL</c> if set, otherwise the local docker-compose SQL Server.
/// </summary>
public sealed class SqlServerDatabase : IAsyncLifetime
{
    private const string DefaultServer =
        "Server=localhost,1433;User Id=sa;Password=Attendance_Dev_2026!;TrustServerCertificate=True;Encrypt=True";

    public SqlServerDatabase()
    {
        var server = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ATTENDANCE_TEST_SQL") ?? DefaultServer)
        {
            InitialCatalog = $"AttendanceManagement_IT_{Guid.NewGuid():N}",
            ConnectTimeout = 10,
        };
        ConnectionString = server.ConnectionString;
    }

    public string ConnectionString { get; }

    public async Task InitializeAsync()
    {
        await using var db = CreateSystemContext();
        try
        {
            await db.Database.MigrateAsync();
        }
        catch (SqlException ex)
        {
            throw new InvalidOperationException(
                "SQL Server is not reachable. Start it with `docker compose up -d` and wait for `docker compose ps` to show " +
                "\"healthy\" (or set ATTENDANCE_TEST_SQL to another server).", ex);
        }

        await DatabaseInitializer.EnableReadCommittedSnapshotAsync(db, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateSystemContext();
        await db.Database.EnsureDeletedAsync();
    }

    /// <summary>A context for one tenant, as a request of that tenant would get it (filters and write guard on).</summary>
    public AttendanceDbContext CreateContext(Guid? tenantId)
    {
        var tenantContext = new TenantContext();
        if (tenantId is { } id)
        {
            tenantContext.SetTenant(id);
        }

        return CreateContext(tenantContext);
    }

    /// <summary>A context in system scope (like the seeder): may write any tenant's data. Query filters still apply.</summary>
    public AttendanceDbContext CreateSystemContext()
    {
        var tenantContext = new TenantContext();
        _ = tenantContext.BeginSystemScope(); // kept open for the lifetime of this test context
        return CreateContext(tenantContext);
    }

    private AttendanceDbContext CreateContext(TenantContext tenantContext)
    {
        var options = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseSqlServer(ConnectionString)
            .AddInterceptors(new TenantWriteGuardInterceptor(tenantContext))
            .Options;
        return new AttendanceDbContext(options, tenantContext);
    }

    /// <summary>Creates a tenant with <paramref name="employeeCount"/> employees (each with a login user).</summary>
    public async Task<TestTenant> CreateTenantAsync(int employeeCount = 1, string? employeeNumberPrefix = null)
    {
        await using var db = CreateSystemContext();
        var tenant = Tenant.Create($"Tenant {Guid.NewGuid():N}");
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        var employeeIds = new List<Guid>();
        var userIds = new List<Guid>();
        for (var i = 0; i < employeeCount; i++)
        {
            var user = NewUser(tenant.Id);
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var number = employeeNumberPrefix is null ? null : $"{employeeNumberPrefix}{i}";
            var employee = Employee.Create(tenant.Id, user.Id, $"Employee {i}", number);
            db.Employees.Add(employee);
            await db.SaveChangesAsync();

            employeeIds.Add(employee.Id);
            userIds.Add(user.Id);
        }

        return new TestTenant(tenant.Id, employeeIds, userIds);
    }

    public static ApplicationUser NewUser(Guid tenantId, string? email = null)
    {
        email ??= $"{Guid.NewGuid():N}@it.test";
        return new ApplicationUser
        {
            TenantId = tenantId,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };
    }
}

public sealed record TestTenant(Guid TenantId, IReadOnlyList<Guid> EmployeeIds, IReadOnlyList<Guid> UserIds)
{
    public Guid EmployeeId => EmployeeIds[0];
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerDatabase>
{
    public const string Name = "SqlServer";
}
