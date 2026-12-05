using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Application.Errors;
using VideoService.Application.Uploads;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence.Stores;

// حجز الرفع وإنهاؤه وتحريره Transactions قصيرة، مستقلة عن نقل الملفات.
public sealed class UploadStore(ServiceDbContext db) : IUploadStore
{
    public async Task ReserveAsync(Video existing, UploadReservation reservation, CancellationToken cancellationToken)
    {
        var attempt = reservation.Attempt;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var reserved = await db.Videos
            .Where(x => x.Id == existing.Id && x.State == VideoState.Created && x.Revision == existing.Revision)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.State, VideoState.Uploading)
                .SetProperty(x => x.Revision, x => x.Revision + 1)
                .SetProperty(x => x.UpdatedAtUnixMs, attempt.StartedAtUnixMs), cancellationToken);

        if (reserved != 1)
            throw new VideoOperationException("upload_in_progress", FailureKind.Conflict);

        db.Uploads.Add(attempt);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task FinalizeAsync(UploadReservation reservation, ReceivedUploadSource source, CancellationToken cancellationToken)
    {
        var attempt = reservation.Attempt;
        var reservedRevision = reservation.Revision;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var changed = await db.Videos
            .Where(x => x.Id == attempt.VideoId && x.State == VideoState.Uploading && x.Revision == reservedRevision)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.State, VideoState.Queued)
                .SetProperty(x => x.SourceStorageKey, attempt.FinalSourceKey)
                .SetProperty(x => x.SourceByteCount, source.ByteCount)
                .SetProperty(x => x.SourceSha256, source.Sha256)
                .SetProperty(x => x.Revision, x => x.Revision + 1)
                .SetProperty(x => x.UpdatedAtUnixMs, now), cancellationToken);

        if (changed != 1 || attempt.LeaseExpiresAtUnixMs <= now)
            throw new VideoOperationException("upload_ownership_lost", FailureKind.Conflict);

        var finalized = await db.Uploads.Where(x => x.Id == attempt.Id && x.VideoId == attempt.VideoId && x.State == UploadState.Receiving && x.LeaseExpiresAtUnixMs > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, UploadState.Finalized)
                .SetProperty(x => x.BytesReceived, source.ByteCount), cancellationToken);
        if (finalized != 1) throw new VideoOperationException("upload_ownership_lost", FailureKind.Conflict);
        db.Jobs.Add(new ProcessingJob
        {
            Id = Guid.NewGuid(),
            VideoId = attempt.VideoId,
            Kind = JobKind.Transcode,
            AvailableAtUnixMs = now
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AbandonAsync(UploadReservation reservation, CancellationToken cancellationToken)
    {
        // نمسح tracking بعد rollback حتى لا تُحفظ قيم provisional في محاولة الاسترداد.
        db.ChangeTracker.Clear();
        var attempt = reservation.Attempt;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var reset = await db.Videos.Where(x => x.Id == attempt.VideoId && x.State == VideoState.Uploading &&
                x.Revision == reservation.Revision && x.SourceStorageKey == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, VideoState.Created)
                .SetProperty(x => x.Revision, x => x.Revision + 1).SetProperty(x => x.UpdatedAtUnixMs, now), cancellationToken);
        if (reset == 1)
            await db.Uploads.Where(x => x.Id == attempt.Id && x.State == UploadState.Receiving)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, UploadState.Abandoned), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
