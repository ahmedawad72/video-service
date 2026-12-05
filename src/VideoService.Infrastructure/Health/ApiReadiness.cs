using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using VideoService.Infrastructure.Storage;
using VideoService.Infrastructure.Persistence;

namespace VideoService.Infrastructure.Health;
public sealed class ApiReadiness(ServiceDbContext db, ServicePaths paths) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await db.Database.CanConnectAsync(cancellationToken))
                return HealthCheckResult.Unhealthy("database_unavailable");

            if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
                return HealthCheckResult.Unhealthy("database_migration_required");

            // A successful connection can still point to an empty SQLite file; touch a required table too.
            await db.Videos.AsNoTracking().Select(x => x.Id).Take(1).ToListAsync(cancellationToken);
            paths.CheckMediaWritable();
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("api_dependency_unavailable");
        }
    }
}
