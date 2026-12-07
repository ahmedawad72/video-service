namespace VideoService.Api.Contracts;

public sealed record UploadVideoResponse(Guid VideoId, string State, string StatusUrl);
