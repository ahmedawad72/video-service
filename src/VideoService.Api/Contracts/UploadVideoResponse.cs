namespace VideoService.Api.Contracts;

/// <summary>
/// Acknowledges that a complete source and its processing job were committed.
/// </summary>
/// <remarks>
/// Queued describes the accepted operation. The worker may already be advancing the job by the time the
/// client receives the response.
/// </remarks>
/// <param name="VideoId">The identifier of the video whose source was accepted.</param>
/// <param name="State">The Queued acceptance state.</param>
/// <param name="StatusUrl">The resource to poll for subsequent processing state.</param>
public sealed record UploadVideoResponse(Guid VideoId, string State, string StatusUrl);
