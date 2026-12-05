using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VideoService.Infrastructure.Storage;

namespace VideoService.Infrastructure.Persistence;

/// <summary>
/// Applies schema migrations only when the operator explicitly requests setup.
/// </summary>
/// <remarks>
/// Normal API startup must not silently create a missing database. The setup path is the only place
/// that enables SQLite ReadWriteCreate mode.
/// </remarks>
public static class DatabaseSetup
{
    /// <summary>
    /// Creates the known storage directories and applies pending EF Core migrations.
    /// </summary>
    /// <remarks>
    /// This method is called only for the explicit --migrate command. A separate context enables file
    /// creation for setup without changing the runtime connection mode.
    /// </remarks>
    public static async Task ApplyDatabaseMigrationsAsync(ServicePaths paths)
    {
        paths.InitializeDirectories();
        // Allow SQLite to create its file only during explicit setup.
        // The runtime connection remains ReadWrite, so a missing database is detected rather than hidden.
        var connection = new SqliteConnectionStringBuilder(paths.ConnectionString)
        {
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
        await using var db = new ServiceDbContext(new DbContextOptionsBuilder<ServiceDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
    }
}
