using VideoService.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VideoService.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ServiceDbContext>
{
    public ServiceDbContext CreateDbContext(string[] args)
    {
        var root = Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")
            ?? throw new InvalidOperationException("Load tools/Use-ServiceEnvironment.ps1 first.");
        var paths = new ServicePaths(root);
        var options = new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options;
        return new ServiceDbContext(options);
    }
}
