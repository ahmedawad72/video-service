using VideoService.Core;

namespace VideoService.Api.Contracts;

public sealed record VideoStatusResponse(Guid VideoId, string Title, string State, string? Stage, int? AttemptNumber,
    SourceInfo? Source, IReadOnlyList<RenditionResponse> Renditions, string? PlaybackUrl,
    ProcessingErrorResponse? Error, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
