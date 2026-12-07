using VideoService.Api.Contracts;
using VideoService.Api.Routing;
using VideoService.Application.Videos;
using VideoService.Core;

namespace VideoService.Api.Mapping;
public static class VideoStatusResponseMapper
{
    public static VideoStatusResponse Map(VideoStatus status) => new(status.VideoId, status.Title, status.State.ToString(), status.Stage?.ToString(),
        status.AttemptNumber, status.Source, MapRenditions(status),
        status.State == VideoState.Ready ? VideoRoutes.MasterPlaylist(status.VideoId) : null,
        status.State == VideoState.Failed && status.ErrorCode is { } code
            ? new ProcessingErrorResponse(code, PublicFailureMessages.For(code), ProcessingFailurePolicy.IsRetryable(code)) : null,
        status.CreatedAtUtc, status.UpdatedAtUtc);

    public static IReadOnlyList<RenditionResponse> MapRenditions(VideoStatus status) =>
        status.Renditions.Select(x => new RenditionResponse(x.Width, x.Height)).ToArray();
}
