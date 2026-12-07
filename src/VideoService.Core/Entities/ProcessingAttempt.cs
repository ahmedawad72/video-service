namespace VideoService.Core;

public sealed class ProcessingAttempt
{
    public Guid Id { get; set; }
    public long? CleanedAtUnixMs { get; set; }
    public Guid JobId { get; set; }
    public int AttemptNumber { get; set; }
    public string PipelineVersion { get; set; } = "";
    public string SettingsSnapshotJson { get; set; } = "{}";
    public string OutputPrefix { get; set; } = "";
    public string? MasterPlaylistKey { get; set; }
    public long StartedAtUnixMs { get; set; }
    public long? CompletedAtUnixMs { get; set; }
    public string? MetricsJson { get; set; }
    public string? ErrorCode { get; set; }
}

