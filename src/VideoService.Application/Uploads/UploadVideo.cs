using Microsoft.Extensions.Logging;
using VideoService.Application.Abstractions;
using VideoService.Application.Errors;
using VideoService.Core;

namespace VideoService.Application.Uploads;

// ينسق Upload دون معرفة EF Core أو Filesystem أو HTTP.
public sealed class UploadVideo(IVideoStore videos, IUploadStore uploads, IUploadSourceStorage storage, ILogger<UploadVideo> logger,
    MediaWorkLimits? limits = null)
{
    public async Task ExecuteAsync(Guid videoId, Stream input, long? declaredLength, CancellationToken cancellationToken)
    {
        var video = await ValidateAsync(videoId, declaredLength, cancellationToken);
        var reservation = new UploadReservation(storage.CreateAttempt(videoId), video.Revision + 1);
        await uploads.ReserveAsync(video, reservation, cancellationToken);

        try
        {
            var received = await storage.ReceiveAsync(input, declaredLength, reservation.Attempt, cancellationToken);
            storage.Promote(reservation.Attempt);
            // بعد اكتمال الملف ننهي Transaction حتى لو انقطع العميل؛ الملفات وSQLite ليسا Transaction واحدة.
            await uploads.FinalizeAsync(reservation, received, CancellationToken.None);
        }
        catch
        {
            await RecoverAsync(reservation);
            throw;
        }
    }

    private async Task<Video> ValidateAsync(Guid id, long? length, CancellationToken cancellationToken)
    {
        var video = await videos.FindAsync(id, cancellationToken)
            ?? throw new VideoOperationException("video_not_found", FailureKind.NotFound);
        if (video.State != VideoState.Created)
            throw new VideoOperationException(video.State switch
            {
                VideoState.Uploading => "upload_in_progress",
                VideoState.Queued or VideoState.Processing or VideoState.Ready => "content_already_received",
                _ => "invalid_video_state"
            }, FailureKind.Conflict);
        if (length == 0) throw new VideoOperationException("empty_upload", FailureKind.Validation);
        if (length < 0) throw new VideoOperationException("invalid_upload_length", FailureKind.Validation);
        if (length > (limits ?? MediaWorkLimits.Default).MaxUploadBytes)
            throw new VideoOperationException("upload_too_large", FailureKind.PayloadTooLarge);
        return video;
    }

    private async Task RecoverAsync(UploadReservation reservation)
    {
        // فشل حذف الملف لا يمنع محاولة تحرير الحجز، ولا يخفي سبب فشل الرفع الأصلي.
        try { storage.RemovePartial(reservation.Attempt); }
        catch (Exception error) { logger.LogWarning(error, "Partial upload cleanup failed: {UploadId}", reservation.Attempt.Id); }
        try { await uploads.AbandonAsync(reservation, CancellationToken.None); }
        catch (Exception error) { logger.LogWarning(error, "Upload reservation recovery failed: {UploadId}", reservation.Attempt.Id); }
    }
}
