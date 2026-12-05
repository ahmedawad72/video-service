using VideoService.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VideoService.Infrastructure.Persistence;

/// <summary>
/// Creates the service DbContext for EF Core design-time commands.
/// </summary>
/// <remarks>
/// It uses the explicit service root and the same SQLite connection configuration as the runtime.
/// Creating the context does not create a database or apply migrations.
/// </remarks>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ServiceDbContext>
{
    /// <summary>
    /// Builds a DbContext for EF Core tooling using the configured service root.
    /// </summary>
    /// <remarks>
    /// The returned context uses the existing database in ReadWrite mode. Schema creation is handled by the
    /// explicit setup command instead.
    /// </remarks>
    public ServiceDbContext CreateDbContext(string[] args)
    {
        var root = Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")
            ?? throw new InvalidOperationException("Load tools/Use-ServiceEnvironment.ps1 first.");
        var paths = new ServicePaths(root);
        var options = new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options;
        return new ServiceDbContext(options);
    }
}
