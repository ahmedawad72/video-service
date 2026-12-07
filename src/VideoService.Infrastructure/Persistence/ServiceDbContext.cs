using Microsoft.EntityFrameworkCore;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence;

public sealed class ServiceDbContext(DbContextOptions<ServiceDbContext> options) : DbContext(options)
{
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<ProcessingJob> Jobs => Set<ProcessingJob>();
    public DbSet<ProcessingAttempt> Attempts => Set<ProcessingAttempt>();
    public DbSet<VideoRendition> Renditions => Set<VideoRendition>();
    public DbSet<UploadAttempt> Uploads => Set<UploadAttempt>();

    protected override void OnModelCreating(ModelBuilder model) =>
        model.ApplyConfigurationsFromAssembly(typeof(ServiceDbContext).Assembly);
}
