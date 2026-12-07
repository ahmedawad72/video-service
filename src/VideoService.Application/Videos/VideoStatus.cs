using VideoService.Core;

namespace VideoService.Application.Videos;

public sealed record VideoStatus(Guid VideoId, string Title, VideoState State, ProcessingStage? Stage,
    int? AttemptNumber, SourceInfo? Source, IReadOnlyList<RenditionSize> Renditions, string? ErrorCode,
    DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
