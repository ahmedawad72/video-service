namespace VideoService.Application.Playback;

public sealed record MediaAsset(string Path, string ContentType, DateTimeOffset LastModified, string EntityTag);
