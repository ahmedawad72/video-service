namespace VideoService.Api.Contracts;

/// <summary>
/// Describes the dimensions of one rendition in the published processing attempt.
/// </summary>
/// <remarks>
/// These dimensions come from persisted output metadata, not from a prediction made before encoding.
/// </remarks>
/// <param name="Width">The produced width in pixels.</param>
/// <param name="Height">The produced height in pixels.</param>
public sealed record RenditionResponse(int Width, int Height);
