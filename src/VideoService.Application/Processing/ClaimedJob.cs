namespace VideoService.Application.Processing;

/// <summary>
/// Carries the identifiers and ownership token for one successfully claimed attempt.
/// </summary>
/// <remarks>
/// The worker passes this record back to JobStore for stage changes and completion. Possessing the
/// record alone is insufficient: each write rechecks the current lease in the database.
/// </remarks>
/// <param name="JobId">The durable processing job identifier.</param>
/// <param name="VideoId">The video whose source will be processed.</param>
/// <param name="AttemptId">The new isolated execution identifier.</param>
/// <param name="Token">The fencing token required for later conditional writes.</param>
/// <param name="SourceKey">The generated key of the completed source file.</param>
/// <param name="OutputPrefix">The generated final prefix reserved for this attempt.</param>
public sealed record ClaimedJob(Guid JobId, Guid VideoId, Guid AttemptId, Guid Token, string SourceKey, string OutputPrefix);

