using VideoService.Application.Abstractions;
using VideoService.Application.Errors;

namespace VideoService.Application.Videos;

public sealed class GetVideoStatus(IVideoStatusReader reader)
{
    public async Task<VideoStatus> ExecuteAsync(Guid id, CancellationToken cancellationToken) =>
        await reader.ReadAsync(id, cancellationToken)
        ?? throw new VideoOperationException("video_not_found", FailureKind.NotFound);
}
