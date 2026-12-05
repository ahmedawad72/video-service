namespace VideoService.Application.Videos;

public sealed record VideoPage(IReadOnlyList<VideoListItem> Items, string? NextCursor);
