using VideoService.Core;

namespace VideoService.Api.Contracts;

/// <summary>
/// Represents the public read model for a video's lifecycle and published output.
/// </summary>
/// <remarks>
/// Optional fields remain null until their data is available. Internal storage keys, lease tokens and
/// raw encoder diagnostics are deliberately excluded.
/// </remarks>
/// <param name="VideoId">The stable video identifier.</param>
/// <param name="Title">The normalized video title.</param>
/// <param name="State">The persisted video lifecycle state.</param>
/// <param name="Stage">The current processing step, when available.</param>
/// <param name="AttemptNumber">The latest processing attempt number, or null before a claim.</param>
/// <param name="Source">The accepted source summary, persisted at successful publication.</param>
/// <param name="Renditions">The dimensions belonging to the selected published attempt.</param>
/// <param name="PlaybackUrl">The local HLS master route for a Ready video; otherwise null.</param>
/// <param name="Error">A client-safe error from the latest attempt, when one was recorded.</param>
/// <param name="CreatedAtUtc">The creation timestamp expressed in UTC.</param>
/// <param name="UpdatedAtUtc">The timestamp of the latest recorded update expressed in UTC.</param>
public sealed record VideoStatusResponse(Guid VideoId, string Title, string State, string? Stage, int? AttemptNumber,
    SourceInfo? Source, IReadOnlyList<RenditionResponse> Renditions, string? PlaybackUrl,
    ProcessingErrorResponse? Error, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
