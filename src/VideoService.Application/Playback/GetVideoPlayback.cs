using VideoService.Application.Videos;

namespace VideoService.Application.Playback;

public sealed class GetVideoPlayback(GetVideoStatus statuses, GetPublishedMedia media)
{
    public async Task<VideoStatus> ExecuteAsync(Guid id, CancellationToken cancellationToken)
    {
        var status = await statuses.ExecuteAsync(id, cancellationToken);
        PlaybackAvailability.EnsureReady(status.State);

        // نتحقق من الملف المنشور بعد قراءة الحالة. لو بدأ الحذف بين القراءتين، لا نصدر رابطًا جديدًا.
        await media.ExecuteAsync(id, "master.m3u8", cancellationToken);
        return status;
    }
}
