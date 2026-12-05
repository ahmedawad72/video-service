namespace VideoService.Application.Playback;

// Descriptor داخلي للـHTTP adapter؛ لا يُسلسل Path في Status responses.
public sealed record MediaAsset(string Path, string ContentType, DateTimeOffset LastModified, string EntityTag);
