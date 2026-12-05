namespace VideoService.Api.Contracts;
public sealed record VideoListItemResponse(Guid VideoId, string Title, string State, DateTime CreatedAtUtc);
