using VideoService.Application.Errors;
using VideoService.Core;

namespace VideoService.Application.Playback;

internal static class PlaybackAvailability
{
    public static void EnsureReady(VideoState state)
    {
        if (state is VideoState.Deleting or VideoState.Deleted)
            throw new VideoOperationException("video_deleted", FailureKind.Gone);
        if (state != VideoState.Ready)
            throw NotReady();
    }

    public static VideoOperationException NotReady() => new("video_not_ready", FailureKind.Conflict);
}
