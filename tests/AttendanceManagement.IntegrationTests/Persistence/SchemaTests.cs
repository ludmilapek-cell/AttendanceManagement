using AttendanceManagement.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.IntegrationTests.Persistence;

[Collection(SqlServerCollection.Name)]
public class SchemaTests(SqlServerDatabase database)
{
    [Fact]
    public async Task Migrations_are_complete_and_match_the_model()
    {
        await using var db = database.CreateSystemContext();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges(), "The EF model has changes that are not in a migration.");
    }

    [Theory]
    [InlineData("UX_Shifts_OpenPerEmployee", "([ClockOutAt] IS NULL)")]
    [InlineData("UX_Employees_TenantId_EmployeeNumber", "([EmployeeNumber] IS NOT NULL)")]
    [InlineData("EmailIndex", "([NormalizedEmail] IS NOT NULL)")]
    public async Task Filtered_unique_indexes_exist(string indexName, string expectedFilter)
    {
        await using var db = database.CreateSystemContext();

        var filter = await db.Database.SqlQuery<string>(
                $"SELECT filter_definition AS [Value] FROM sys.indexes WHERE name = {indexName} AND is_unique = 1")
            .SingleAsync();

        Assert.Equal(expectedFilter, filter);
    }

    [Theory]
    [InlineData("CK_Shifts_ClockOutAfterClockIn")]
    [InlineData("CK_Shifts_ClockOutComplete")]
    public async Task Check_constraints_exist(string name)
    {
        await using var db = database.CreateSystemContext();

        var count = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM sys.check_constraints WHERE name = {name}").SingleAsync();

        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("FK_Shifts_Employees", 2)]
    [InlineData("FK_Employees_Users", 2)]
    [InlineData("FK_Employees_Tenants", 1)]
    [InlineData("FK_AspNetUsers_Tenants", 1)]
    public async Task Foreign_keys_include_the_tenant_and_never_cascade(string name, int columnCount)
    {
        await using var db = database.CreateSystemContext();

        var columns = await db.Database.SqlQuery<int>(
            $"""
             SELECT COUNT(*) AS [Value] FROM sys.foreign_key_columns fkc
             JOIN sys.foreign_keys fk ON fk.object_id = fkc.constraint_object_id
             WHERE fk.name = {name} AND fk.delete_referential_action = 0
             """).SingleAsync();

        Assert.Equal(columnCount, columns);
    }

    [Fact]
    public async Task Read_committed_snapshot_is_enabled()
    {
        await using var db = database.CreateSystemContext();

        var enabled = await db.Database.SqlQueryRaw<bool>(
            "SELECT is_read_committed_snapshot_on AS [Value] FROM sys.databases WHERE name = DB_NAME()").SingleAsync();

        Assert.True(enabled);
    }
}
