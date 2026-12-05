using VideoService.Core;
namespace VideoService.Application.Videos;

public sealed record VideoListItem(Guid VideoId, string Title, VideoState State, long CreatedAtUnixMs);
