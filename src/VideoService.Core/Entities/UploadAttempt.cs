namespace VideoService.Core;

public sealed class UploadAttempt
{
    public Guid Id { get; set; }
    public long? CleanedAtUnixMs { get; set; }
    public Guid VideoId { get; set; }
    public UploadState State { get; set; }
    public string TemporaryKey { get; set; } = "";
    public string FinalSourceKey { get; set; } = "";
    public long StartedAtUnixMs { get; set; }
    public long LeaseExpiresAtUnixMs { get; set; }
    public long BytesReceived { get; set; }
}

