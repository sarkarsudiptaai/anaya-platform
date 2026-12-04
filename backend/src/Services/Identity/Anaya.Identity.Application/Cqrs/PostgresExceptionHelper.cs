using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Cqrs;

/// <summary>
/// Detects a Postgres unique-violation (SQLSTATE 23505) without taking a dependency
/// on the Npgsql provider in the Application project. The pre-insert ExistsAsync
/// checks in the handlers catch the normal duplicate case; this is only the race
/// fallback for two concurrent inserts of the same business key.
/// </summary>
internal static class PostgresExceptionHelper
{
    public static bool IsUniqueViolation(DbUpdateException ex)
    {
        var inner = ex.InnerException;
        if (inner is null || inner.GetType().Name != "PostgresException")
        {
            return false;
        }

        var sqlState = inner.GetType().GetProperty("SqlState")?.GetValue(inner) as string;
        return sqlState == "23505";
    }
}
