namespace VideoService.Api.Contracts;

/// <summary>
/// Returns the new video identifier and the local routes used for upload and status.
/// </summary>
/// <remarks>
/// The upload URL is a normal service route, not a signed storage URL. Clients send the file separately
/// after receiving this response.
/// </remarks>
/// <param name="VideoId">The newly created video identifier.</param>
/// <param name="State">The Created lifecycle state.</param>
/// <param name="UploadUrl">The raw-content PUT route for this video.</param>
/// <param name="StatusUrl">The status route also returned in the Location header.</param>
public sealed record CreateVideoResponse(Guid VideoId, string State, string UploadUrl, string StatusUrl);
