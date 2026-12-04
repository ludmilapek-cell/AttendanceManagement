using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AttendanceManagement.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// Applies migrations, enables READ_COMMITTED_SNAPSHOT and seeds demo data, each only if switched on in the
    /// "Database" section. Intended for local development; production runs migrations from the deployment pipeline.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var options = services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        if (!options.MigrateOnStartup && !options.SeedDemoData)
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer).FullName!);

        if (options.MigrateOnStartup)
        {
            await db.Database.MigrateAsync(cancellationToken);
            await EnableReadCommittedSnapshotAsync(db, cancellationToken);
            logger.LogInformation("Database migrated");
        }

        if (options.SeedDemoData)
        {
            await DevDataSeeder.SeedAsync(scope.ServiceProvider, cancellationToken);
        }
    }

    /// <summary>
    /// Readers don't block punch writers (design section 3). ALTER DATABASE can't run inside a migration's
    /// transaction, so it's applied here.
    /// </summary>
    internal static async Task EnableReadCommittedSnapshotAsync(AttendanceDbContext db, CancellationToken cancellationToken)
    {
        var enabled = await db.Database
            .SqlQueryRaw<bool>("SELECT is_read_committed_snapshot_on AS [Value] FROM sys.databases WHERE name = DB_NAME()")
            .SingleAsync(cancellationToken);

        if (!enabled)
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE", cancellationToken);
        }
    }
}
