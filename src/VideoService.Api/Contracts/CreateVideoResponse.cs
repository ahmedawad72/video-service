namespace VideoService.Api.Contracts;

public sealed record CreateVideoResponse(Guid VideoId, string State, string UploadUrl, string StatusUrl);
