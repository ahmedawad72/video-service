using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Application.Processing;
using VideoService.Core;
using VideoService.Infrastructure.Media;

namespace VideoService.Infrastructure.Persistence.Stores;

public sealed class JobStore(ServiceDbContext db, MediaWorkLimits? limits = null) : IJobStore
{
    public const long LeaseMilliseconds = 60 * 1000;
    public async Task<ClaimedJob?> ClaimNextPendingTranscodeJobAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var candidate = await db.Jobs.AsNoTracking().Where(x => x.Kind == JobKind.Transcode && x.Status == JobStatus.Pending &&
                x.AvailableAtUnixMs <= now && x.AttemptCount < x.MaxAttempts)
            .OrderBy(x => x.AvailableAtUnixMs).ThenBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (candidate is null) return null;
        var token = Guid.NewGuid();
        var attemptId = Guid.NewGuid();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // The conditional update is the claim. If another writer changed status or attempt count,
        // zero rows are affected and this transaction returns without committing.
        var claimed = await db.Jobs.Where(x => x.Id == candidate.Id && x.Status == JobStatus.Pending && x.AttemptCount == candidate.AttemptCount)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, JobStatus.Running).SetProperty(x => x.LeaseToken, token)
                .SetProperty(x => x.LeaseExpiresAtUnixMs, now + LeaseMilliseconds).SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1), cancellationToken);
        if (claimed != 1) return null;
        var video = await db.Videos.AsNoTracking().SingleAsync(x => x.Id == candidate.VideoId, cancellationToken);
        if (video.State != VideoState.Queued || video.SourceStorageKey is null) throw new MediaFailure("invalid_job_state");
        // Claiming the job and moving its video into Processing must succeed in the same transaction.
        var moved = await db.Videos.Where(x => x.Id == video.Id && x.State == VideoState.Queued && x.Revision == video.Revision)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, VideoState.Processing).SetProperty(x => x.Stage, ProcessingStage.Probing)
                .SetProperty(x => x.Revision, x => x.Revision + 1).SetProperty(x => x.UpdatedAtUnixMs, now), cancellationToken);
        if (moved != 1) return null;
        // Attempt-specific output prefixes prevent one execution from overwriting another execution's files.
        var outputPrefix = $"data/media/outputs/{video.Id:D}/{attemptId:D}";
        db.Attempts.Add(CreateAttempt(candidate, attemptId, outputPrefix, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(candidate.Id, video.Id, attemptId, token, video.SourceStorageKey, outputPrefix);
    }

    private IQueryable<ProcessingJob> QueryOwnedRunningJob(ClaimedJob job, long now) => db.Jobs.Where(x => x.Id == job.JobId &&
        x.VideoId == job.VideoId && x.Status == JobStatus.Running && x.LeaseToken == job.Token && x.LeaseExpiresAtUnixMs > now && db.Attempts.Any(a => a.Id == job.AttemptId && a.JobId == x.Id && a.CompletedAtUnixMs == null));

    public async Task SaveProcessingPlanSnapshotAsync(ClaimedJob job, SourceInfo source, IReadOnlyList<RenditionSpec> renditions, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // Keep ownership as a database query so it is checked as part of the subsequent write.
        var ownership = QueryOwnedRunningJob(job, now);
        var snapshot = ProcessingPlanSnapshot.Serialize(source, renditions, limits ?? MediaWorkLimits.Default);
        var changed = await db.Attempts.Where(x => x.Id == job.AttemptId && x.JobId == job.JobId && ownership.Any())
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SettingsSnapshotJson, snapshot), token);
        if (changed != 1) throw new MediaFailure("job_ownership_lost");
    }

    public async Task UpdateProcessingStageAsync(ClaimedJob job, ProcessingStage stage, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var ownership = QueryOwnedRunningJob(job, now);
        var changed = await db.Videos.Where(v => v.Id == job.VideoId && v.State == VideoState.Processing && ownership.Any())
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Stage, stage).SetProperty(x => x.UpdatedAtUnixMs, now)
                .SetProperty(x => x.Revision, x => x.Revision + 1), cancellationToken);
        if (changed != 1) throw new MediaFailure("job_ownership_lost");
    }

    public async Task<bool> CommitValidatedHlsPublicationAsync(ClaimedJob job, SourceInfo source, IReadOnlyList<EncodedRendition> renditions,
        string metricsJson, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryCompleteOwnedJobAsync(job, now, cancellationToken)) return false;
        if (!await TryPublishVideoAsync(job, source, now, cancellationToken)) return false;

        await db.Attempts.Where(x => x.Id == job.AttemptId && x.JobId == job.JobId).ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.CompletedAtUnixMs, now).SetProperty(x => x.MasterPlaylistKey, job.OutputPrefix + "/master.m3u8")
                .SetProperty(x => x.MetricsJson, metricsJson), cancellationToken);
        AddRenditions(job.AttemptId, source, renditions);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<bool> TryCompleteOwnedJobAsync(ClaimedJob job, long now, CancellationToken cancellationToken)
    {
        var changed = await QueryOwnedRunningJob(job, now)
            .ExecuteUpdateAsync(set => set
                .SetProperty(job => job.Status, JobStatus.Succeeded)
                .SetProperty(job => job.LeaseToken, (Guid?)null)
                .SetProperty(job => job.LeaseExpiresAtUnixMs, (long?)null), cancellationToken);
        return changed == 1;
    }

    private async Task<bool> TryPublishVideoAsync(ClaimedJob job, SourceInfo source, long now, CancellationToken cancellationToken)
    {
        var sourceJson = JsonSerializer.Serialize(source, JsonSerializerOptions.Web);
        var changed = await db.Videos.Where(video => video.Id == job.VideoId && video.State == VideoState.Processing && video.PublishedAttemptId == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(video => video.State, VideoState.Ready)
                .SetProperty(video => video.Stage, (ProcessingStage?)null)
                .SetProperty(video => video.PublishedAttemptId, job.AttemptId)
                .SetProperty(video => video.SourceInfoJson, sourceJson)
                .SetProperty(video => video.UpdatedAtUnixMs, now)
                .SetProperty(video => video.Revision, video => video.Revision + 1), cancellationToken);
        return changed == 1;
    }

    public async Task MarkProcessingJobFailedAsync(ClaimedJob job, string code, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Only the current, unexpired owner may record failure. A stale caller leaves state unchanged.
        var current = await QueryOwnedRunningJob(job, now).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (current is null) return;
        var retry = ProcessingFailurePolicy.IsRetryable(code) && current.AttemptCount < current.MaxAttempts;
        var available = now + ProcessingFailurePolicy.BackoffMilliseconds(current.AttemptCount);
        var changed = await QueryOwnedRunningJob(job, now).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, retry ? JobStatus.Pending : JobStatus.Failed)
            .SetProperty(x => x.AvailableAtUnixMs, available)
            .SetProperty(x => x.ErrorCode, code).SetProperty(x => x.LeaseToken, (Guid?)null)
            .SetProperty(x => x.LeaseExpiresAtUnixMs, (long?)null), cancellationToken);
        if (changed != 1) return;
        var failed = await db.Videos.Where(x => x.Id == job.VideoId && x.State == VideoState.Processing)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, retry ? VideoState.Queued : VideoState.Failed).SetProperty(x => x.Stage, (ProcessingStage?)null)
                .SetProperty(x => x.Revision, x => x.Revision + 1).SetProperty(x => x.UpdatedAtUnixMs, now), cancellationToken);
        if (failed != 1) return;
        await db.Attempts.Where(x => x.Id == job.AttemptId).ExecuteUpdateAsync(s => s.SetProperty(x => x.ErrorCode, code)
            .SetProperty(x => x.CompletedAtUnixMs, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
    private static ProcessingAttempt CreateAttempt(ProcessingJob candidate, Guid attemptId, string outputPrefix, long now)
    {
        return new ProcessingAttempt
        {
            Id = attemptId,
            JobId = candidate.Id,
            AttemptNumber = candidate.AttemptCount + 1,
            PipelineVersion = MediaPolicy.Version,
            OutputPrefix = outputPrefix,
            StartedAtUnixMs = now,
        };
    }

    private void AddRenditions(Guid attemptId, SourceInfo source, IReadOnlyList<EncodedRendition> renditions)
    {
        foreach (var r in renditions) db.Renditions.Add(new VideoRendition
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            Width = r.Spec.Width,
            Height = r.Spec.Height,
            VideoBitrateTarget = r.Spec.MaxVideoBitrate,
            AudioPresent = source.HasAudio,
            PlaylistKey = r.PlaylistKey,
            OutputBytes = r.OutputBytes
        });
    }
}
