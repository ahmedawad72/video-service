using Microsoft.AspNetCore.Mvc;
using VideoService.Api.Contracts;
using VideoService.Api.Mapping;
using VideoService.Api.Routing;
using VideoService.Application.Videos;
using VideoService.Application.Uploads;
using VideoService.Application.Errors;
using VideoService.Api.Security;
using VideoService.Core;

namespace VideoService.Api.Controllers;

[ApiController]
[ServiceFilter(typeof(ManagementAccessFilter))]
[Route(VideoRoutes.Videos)]
public sealed class VideosController(CreateVideo createVideo, UploadVideo uploadVideo, GetVideoStatus statuses,
    ListVideos listing, RetryVideo retryVideo, DeleteVideo deleteVideo, IntegrationAccess access) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<VideoListResponse>> ListAsync([FromQuery] string? state, [FromQuery] string? cursor,
        CancellationToken cancellationToken, [FromQuery] int limit = 20)
    {
        var page = await listing.ExecuteAsync(state, limit, cursor, cancellationToken);
        return Ok(new VideoListResponse(page.Items.Select(x => new VideoListItemResponse(x.VideoId, x.Title, x.State.ToString(),
            DateTimeOffset.FromUnixTimeMilliseconds(x.CreatedAtUnixMs).UtcDateTime)).ToArray(), page.NextCursor));
    }

    [HttpPost("{id:guid}/retry")]
    public async Task<ActionResult<UploadVideoResponse>> RetryAsync(Guid id, CancellationToken cancellationToken)
    {
        var video = await retryVideo.ExecuteAsync(id, cancellationToken);
        var url = VideoRoutes.Status(id);
        return Accepted(url, new UploadVideoResponse(id, video.State.ToString(), url));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var video = await deleteVideo.ExecuteAsync(id, cancellationToken);
        if (video.State == VideoState.Deleted) return NoContent();
        var url = VideoRoutes.Status(id);
        return Accepted(url, new UploadVideoResponse(id, video.State.ToString(), url));
    }

    [HttpPost]
    public async Task<ActionResult<CreateVideoResponse>> CreateVideoAsync([FromBody] CreateVideoRequest request, CancellationToken cancellationToken)
    {
        var key = Request.Headers.TryGetValue("Idempotency-Key", out var values) ? values.ToString() : null;
        
        if (values.Count > 1) 
            throw new VideoOperationException("invalid_idempotency_key", FailureKind.Validation);
        
        var video = await createVideo.ExecuteAsync(request.Title, cancellationToken, key);
        
        var statusUrl = VideoRoutes.Status(video.Id);
        
        return Created(statusUrl, new CreateVideoResponse(video.Id, video.State.ToString(), $"{statusUrl}/content", statusUrl));
    }

    [HttpPut("{id:guid}/content")]
    public async Task<ActionResult<UploadVideoResponse>> UploadVideoContentAsync(Guid id, CancellationToken cancellationToken)
    {
        await uploadVideo.ExecuteAsync(id, Request.Body, Request.ContentLength, cancellationToken);
        var statusUrl = VideoRoutes.Status(id);
        return Accepted(statusUrl, new UploadVideoResponse(id, "Queued", statusUrl));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<VideoStatusResponse>> GetVideoStatusAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = VideoStatusResponseMapper.Map(await statuses.ExecuteAsync(id, cancellationToken));
        return Ok(access.Enabled ? response with { PlaybackUrl = null } : response);
    }
}
