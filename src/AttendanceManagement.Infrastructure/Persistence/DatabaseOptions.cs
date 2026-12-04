namespace AttendanceManagement.Infrastructure.Persistence;

/// <summary>Startup behaviour of the database, bound from the "Database" section. Both default to off.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending EF Core migrations at startup (local development only).</summary>
    public bool MigrateOnStartup { get; set; }

    /// <summary>Insert demo tenants and users if the database has no tenants yet (local development only).</summary>
    public bool SeedDemoData { get; set; }
}
