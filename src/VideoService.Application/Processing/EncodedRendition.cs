using VideoService.Core;

namespace VideoService.Application.Processing;

public sealed record EncodedRendition(RenditionSpec Spec, string PlaylistKey, long OutputBytes);

