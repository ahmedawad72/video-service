namespace VideoService.Core;

/// <summary>
/// Stores the dimensions, playlist key and segment byte count for a validated rendition.
/// </summary>
/// <remarks>
/// The rendition belongs to a processing attempt rather than directly to the video. Only renditions
/// belonging to the published attempt are exposed for playback.
/// </remarks>
public sealed class VideoRendition
{
    public Guid Id { get; set; }
    /// <summary>
    /// The processing attempt that produced and validated this rendition.
    /// </summary>
    public Guid AttemptId { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>
    /// The planned video bitrate cap in bits per second, not a measured HLS bandwidth.
    /// </summary>
    public int VideoBitrateTarget { get; set; }
    public bool AudioPresent { get; set; }
    /// <summary>
    /// The internal variant-playlist key beneath the attempt's output prefix.
    /// </summary>
    public string PlaylistKey { get; set; } = "";
    /// <summary>
    /// The sum of this rendition's segment sizes; playlist-file bytes are not included.
    /// </summary>
    public long OutputBytes { get; set; }
}

