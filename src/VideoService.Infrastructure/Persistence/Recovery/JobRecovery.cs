using Microsoft.EntityFrameworkCore;
using VideoService.Core;
namespace VideoService.Infrastructure.Persistence.Recovery;

// استرداد lease منتهية Transaction واحدة؛ token القديم لا يعود صالحاً بعد إعادة الحجز.
public sealed class JobRecovery(ServiceDbContext db)
{
    public async Task RunAsync(CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var jobs = await db.Jobs.AsNoTracking().Where(x => x.Status == JobStatus.Running && x.LeaseExpiresAtUnixMs <= now)
            .OrderBy(x => x.LeaseExpiresAtUnixMs).Take(50).ToListAsync(token);
        foreach (var job in jobs)
        {
            await using var tx = await db.Database.BeginTransactionAsync(token);
            var retry = job.AttemptCount < job.MaxAttempts;
            var changed = await db.Jobs.Where(x => x.Id == job.Id && x.Status == JobStatus.Running &&
                    x.LeaseToken == job.LeaseToken && x.LeaseExpiresAtUnixMs <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, retry ? JobStatus.Pending : JobStatus.Failed)
                    .SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseExpiresAtUnixMs, (long?)null)
                    .SetProperty(x => x.AvailableAtUnixMs, now + ProcessingFailurePolicy.BackoffMilliseconds(job.AttemptCount))
                    .SetProperty(x => x.ErrorCode, "worker_interrupted"), token);
            if (changed != 1) continue;
            if (job.Kind == JobKind.Transcode)
            {
                await db.Attempts.Where(x => x.JobId == job.Id && x.CompletedAtUnixMs == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.CompletedAtUnixMs, now).SetProperty(x => x.ErrorCode, "worker_interrupted"), token);
                var moved = await db.Videos.Where(x => x.Id == job.VideoId && x.State == VideoState.Processing)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, retry ? VideoState.Queued : VideoState.Failed)
                        .SetProperty(x => x.Stage, (ProcessingStage?)null).SetProperty(x => x.Revision, x => x.Revision + 1)
                        .SetProperty(x => x.UpdatedAtUnixMs, now), token);
                if (moved != 1) continue;
            }
            await tx.CommitAsync(token);
        }
    }
}
