namespace VideoService.Core;
public sealed class ProcessingJob
{
    public Guid Id { get; set; }
    public Guid VideoId { get; set; }
    public JobKind Kind { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public long AvailableAtUnixMs { get; set; }
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public Guid? LeaseToken { get; set; }
    public long? LeaseExpiresAtUnixMs { get; set; }
    public string? ErrorCode { get; set; }
}

