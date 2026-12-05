using Microsoft.AspNetCore.Mvc;
using VideoService.Api.Contracts;
using VideoService.Api.Mapping;
using VideoService.Api.Routing;
using VideoService.Api.Security;
using VideoService.Application.Playback;

namespace VideoService.Api.Controllers;

[ApiController]
[ServiceFilter(typeof(ManagementAccessFilter))]
[Route(VideoRoutes.Videos)]
public sealed class VideoPlaybackController(GetVideoPlayback playback, IntegrationAccess access) : ControllerBase
{
    [HttpGet("{id:guid}/playback")]
    public async Task<ActionResult<PlaybackResponse>> PlaybackAsync(Guid id, CancellationToken cancellationToken)
    {
        var status = await playback.ExecuteAsync(id, cancellationToken);
        var (url, expiresAtUtc) = access.CreatePlaybackUrl(status.VideoId);
        return Ok(new PlaybackResponse(status.VideoId, "hls", url, VideoStatusResponseMapper.MapRenditions(status), expiresAtUtc));
    }
}
