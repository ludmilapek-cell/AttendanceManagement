using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AttendanceManagement.Infrastructure.Persistence;

/// <summary>Recognises SQL Server constraint violations by error number and constraint name.</summary>
internal static class SqlServerErrors
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ConstraintViolation = 547; // CHECK and FOREIGN KEY

    public static bool IsUniqueViolation(DbUpdateException exception, string indexName) =>
        exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation } sql
        && sql.Message.Contains(indexName, StringComparison.Ordinal);

    public static bool IsConstraintViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is SqlException { Number: ConstraintViolation } sql
        && sql.Message.Contains(constraintName, StringComparison.Ordinal);
}
