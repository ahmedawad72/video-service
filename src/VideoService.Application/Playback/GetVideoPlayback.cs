using VideoService.Application.Videos;

namespace VideoService.Application.Playback;

public sealed class GetVideoPlayback(GetVideoStatus statuses, GetPublishedMedia media)
{
    public async Task<VideoStatus> ExecuteAsync(Guid id, CancellationToken cancellationToken)
    {
        var status = await statuses.ExecuteAsync(id, cancellationToken);
        PlaybackAvailability.EnsureReady(status.State);

        await media.ExecuteAsync(id, "master.m3u8", cancellationToken);
        return status;
    }
}
