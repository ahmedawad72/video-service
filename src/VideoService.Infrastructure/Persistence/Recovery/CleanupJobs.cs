using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VideoService.Core;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Persistence.Recovery;

public sealed class CleanupJobs(ServiceDbContext db, OwnedMediaCleanup storage, ILogger<CleanupJobs> logger)
{
    public async Task RunAsync(CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var job = await db.Jobs.AsNoTracking().Where(x => x.Kind == JobKind.Cleanup && x.Status == JobStatus.Pending &&
            x.AvailableAtUnixMs <= now && x.AttemptCount < x.MaxAttempts).OrderBy(x => x.AvailableAtUnixMs).FirstOrDefaultAsync(token);
        if (job is null) return;
        var lease = Guid.NewGuid();
        var claimed = await db.Jobs.Where(x => x.Id == job.Id && x.Status == JobStatus.Pending && x.AttemptCount == job.AttemptCount)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Running).SetProperty(x => x.LeaseToken, lease)
                .SetProperty(x => x.LeaseExpiresAtUnixMs, now + 25 * 60 * 1000).SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1), token);
        if (claimed != 1) return;
        try
        {
            if (!await db.Videos.AnyAsync(x => x.Id == job.VideoId && x.State == VideoState.Deleting, token)) return;
            storage.DeleteVideo(job.VideoId);
            await CompleteAsync(job, lease, token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning(error, "Cleanup failed for video {VideoId}", job.VideoId);
            var retry = job.AttemptCount + 1 < job.MaxAttempts;
            await Owned(job.Id, lease).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, retry ? JobStatus.Pending : JobStatus.Failed)
                .SetProperty(x => x.ErrorCode, "cleanup_failed").SetProperty(x => x.LeaseToken, (Guid?)null)
                .SetProperty(x => x.LeaseExpiresAtUnixMs, (long?)null)
                .SetProperty(x => x.AvailableAtUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ProcessingFailurePolicy.BackoffMilliseconds(job.AttemptCount + 1)), token);
        }
    }
    private async Task CompleteAsync(ProcessingJob job, Guid lease, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        if (await Owned(job.Id, lease).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Succeeded)
            .SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseExpiresAtUnixMs, (long?)null), token) != 1) return;
        var moved = await db.Videos.Where(x => x.Id == job.VideoId && x.State == VideoState.Deleting)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, VideoState.Deleted).SetProperty(x => x.PublishedAttemptId, (Guid?)null)
                .SetProperty(x => x.SourceStorageKey, (string?)null).SetProperty(x => x.Revision, x => x.Revision + 1)
                .SetProperty(x => x.UpdatedAtUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), token);
        if (moved != 1) return;
        await tx.CommitAsync(token);
    }
    private IQueryable<ProcessingJob> Owned(Guid id, Guid lease)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return db.Jobs.Where(x => x.Id == id && x.Status == JobStatus.Running && x.LeaseToken == lease && x.LeaseExpiresAtUnixMs > now);
    }
}
