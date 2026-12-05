namespace VideoService.Core;

/// <summary>
/// Contains the source properties extracted and accepted during probing.
/// </summary>
/// <remarks>
/// Dimensions describe the supported, unrotated input. HasAudio controls whether the encoder maps an
/// audio stream; a silent source does not receive artificial audio.
/// </remarks>
/// <param name="DurationSeconds">The accepted positive source duration in seconds.</param>
/// <param name="Width">The source width in pixels.</param>
/// <param name="Height">The source height in pixels.</param>
/// <param name="HasAudio">Whether one supported audio stream was detected.</param>
public sealed record SourceInfo(double DurationSeconds, int Width, int Height, bool HasAudio);

