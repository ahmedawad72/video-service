using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using VideoService.Api.Routing;
using VideoService.Application.Playback;
using VideoService.Api.Security;

namespace VideoService.Api.Controllers;
[ApiController]
[Route(VideoRoutes.Media)]
public sealed class MediaController(GetPublishedMedia assets, IntegrationAccess access) : ControllerBase
{
    [HttpGet("{id:guid}/{**asset}")]
    [HttpHead("{id:guid}/{**asset}")]
    public async Task<IActionResult> GetPublishedHlsAssetAsync(Guid id, string? asset, CancellationToken cancellationToken)
    {
        if (!access.TryGetPlaybackAsset(id, asset, out var path))
        {
            Response.Headers.CacheControl = "private, no-store";
            return StatusCode(403);
        }
        var media = await assets.ExecuteAsync(id, path, cancellationToken);
        Response.Headers.CacheControl = access.Enabled ? "private, no-store" : "no-cache";
        return PhysicalFile(media.Path, media.ContentType, media.LastModified,
            new EntityTagHeaderValue(media.EntityTag), enableRangeProcessing: true);
    }
}
