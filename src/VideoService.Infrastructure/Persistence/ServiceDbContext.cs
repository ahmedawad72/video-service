using Microsoft.EntityFrameworkCore;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence;

/// <summary>
/// Maps video metadata, jobs, attempts, renditions and uploads to the dedicated SQLite database.
/// </summary>
/// <remarks>
/// Database constraints back up application checks: foreign keys preserve ownership links, filtered
/// unique indexes prevent duplicate active work, and check constraints reject invalid persisted states.
/// </remarks>
public sealed class ServiceDbContext(DbContextOptions<ServiceDbContext> options) : DbContext(options)
{
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<ProcessingJob> Jobs => Set<ProcessingJob>();
    public DbSet<ProcessingAttempt> Attempts => Set<ProcessingAttempt>();
    public DbSet<VideoRendition> Renditions => Set<VideoRendition>();
    public DbSet<UploadAttempt> Uploads => Set<UploadAttempt>();

    /// <summary>
    /// Defines table mappings, relationships, concurrency metadata and database-enforced invariants.
    /// </summary>
    /// <remarks>
    /// Enum values are stored as strings. Restrict delete behavior prevents accidental cascading removal of
    /// lifecycle history. ExecuteUpdate callers must still include and update ownership/revision conditions
    /// explicitly.
    /// </remarks>
    protected override void OnModelCreating(ModelBuilder model) =>
        model.ApplyConfigurationsFromAssembly(typeof(ServiceDbContext).Assembly);
}
