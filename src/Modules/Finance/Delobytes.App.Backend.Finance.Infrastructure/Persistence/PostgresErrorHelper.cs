using Npgsql;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence;

/// <summary>
/// Recognises PostgreSQL unique-constraint violations behind EF Core's update exception.
/// </summary>
internal static class PostgresErrorHelper
{
    /// <summary>
    /// Returns true when the exception chain contains a PostgreSQL unique violation (SQLSTATE 23505).
    /// </summary>
    public static bool IsUniqueViolation(Exception exception)
    {
        Exception? current = exception;

        for (int depth = 0; current != null && depth < 5; depth++)
        {
            if (current is PostgresException postgres && postgres.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }
}
