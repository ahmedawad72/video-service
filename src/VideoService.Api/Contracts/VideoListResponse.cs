namespace VideoService.Api.Contracts;
public sealed record VideoListResponse(IReadOnlyList<VideoListItemResponse> Items, string? NextCursor);
