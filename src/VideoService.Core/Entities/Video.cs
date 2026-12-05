namespace VideoService.Core;


public sealed class Video
{
    public Guid Id { get; set; }
    public string? CreateIdempotencyKey { get; set; }
    public string Title { get; set; } = "";
    public VideoState State { get; set; } = VideoState.Created;
    public ProcessingStage? Stage { get; set; }
    public string? SourceStorageKey { get; set; }
    public long? SourceByteCount { get; set; }
    public string? SourceSha256 { get; set; }
    public string? SourceInfoJson { get; set; }
    public Guid? PublishedAttemptId { get; set; }
    public long CreatedAtUnixMs { get; set; }
    public long UpdatedAtUnixMs { get; set; }
    public long Revision { get; set; }
}

