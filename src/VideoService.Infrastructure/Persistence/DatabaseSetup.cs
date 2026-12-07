using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VideoService.Infrastructure.Storage;

namespace VideoService.Infrastructure.Persistence;

public static class DatabaseSetup
{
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
