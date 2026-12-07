namespace VideoService.Application.Processing;

public sealed record ClaimedJob(Guid JobId, Guid VideoId, Guid AttemptId, Guid Token, string SourceKey, string OutputPrefix);

