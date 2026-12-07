using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using VideoService.Core;
namespace VideoService.Infrastructure.Persistence.Recovery;

// Cleanup ?reconciliation ??????? ??? ???? ??????? ?? ????? ?? ????? ??? in-memory queue.
public sealed class RecoveryMaintenance(JobRecovery jobs, UploadRecovery uploads, CleanupJobs cleanup,
    ServiceDbContext db, OwnedMediaCleanup storage, ILogger<RecoveryMaintenance> logger) : IRecoveryMaintenance
{
    public async Task RunAsync(CancellationToken token)
    {
        await jobs.RunAsync(token);
        try { await uploads.RunAsync(token); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { logger.LogWarning(error, "Abandoned upload cleanup deferred"); }
        await cleanup.RunAsync(token);
        var cutoff = DateTimeOffset.UtcNow.AddHours(-24).ToUnixTimeMilliseconds();
        // ??????? ??? ????? ??????? ????? ??? ???? ?????? ??? ??? ????? ?????? ?? Database.
        var failedSources = await db.Videos.AsNoTracking()
            .Where(video => video.State == VideoState.Failed && video.SourceStorageKey != null &&
                video.UpdatedAtUnixMs < cutoff && db.Jobs.Any(job => job.VideoId == video.Id &&
                    job.Kind == JobKind.Transcode && job.Status == JobStatus.Failed &&
                    (job.ErrorCode == "invalid_media" || job.ErrorCode == "unsupported_media" ||
                     job.ErrorCode == "output_validation_failed")))
            .Select(video => video.Id).Take(50).ToListAsync(token);
        foreach (var videoId in failedSources)
        {
            try { storage.DeleteSources(videoId); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { logger.LogWarning(error, "Failed source cleanup deferred: {VideoId}", videoId); continue; }

            await db.Videos.Where(video => video.Id == videoId && video.State == VideoState.Failed &&
                    video.SourceStorageKey != null)
                .ExecuteUpdateAsync(update => update.SetProperty(video => video.SourceStorageKey, (string?)null)
                    .SetProperty(video => video.Revision, video => video.Revision + 1), token);
        }
        var stale = await db.Attempts.AsNoTracking().Where(x => x.CompletedAtUnixMs < cutoff && x.CleanedAtUnixMs == null &&
                !db.Videos.Any(v => v.PublishedAttemptId == x.Id))
            .Join(db.Jobs, a => a.JobId, j => j.Id, (a, j) => new { AttemptId = a.Id, j.VideoId }).Take(50).ToListAsync(token);
        foreach (var attempt in stale)
        {
            try { storage.DeleteAttempt(attempt.VideoId, attempt.AttemptId); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { logger.LogWarning(error, "Attempt cleanup deferred: {AttemptId}", attempt.AttemptId); continue; }
            await db.Attempts.Where(x => x.Id == attempt.AttemptId).ExecuteUpdateAsync(
                s => s.SetProperty(x => x.CleanedAtUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), token);
        }
    }
}
