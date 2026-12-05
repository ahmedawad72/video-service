using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
namespace VideoService.Infrastructure.Persistence.Recovery;

// Cleanup وreconciliation يستندان إلى حالة محفوظة؛ لا يعتمد أي منهما على in-memory queue.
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
