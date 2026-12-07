namespace VideoService.Core;

public sealed class VideoRendition
{
    public Guid Id { get; set; }
    public Guid AttemptId { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int VideoBitrateTarget { get; set; }
    public bool AudioPresent { get; set; }
    public string PlaylistKey { get; set; } = "";
    public long OutputBytes { get; set; }
}

