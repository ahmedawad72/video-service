namespace VideoService.Core;

/// <summary>
/// Records one execution of a durable processing job.
/// </summary>
/// <remarks>
/// Each attempt has its own output prefix, settings snapshot and completion details. Storing an attempt
/// does not publish its files; Video.PublishedAttemptId selects the visible output.
/// </remarks>
public sealed class ProcessingAttempt
{
    public Guid Id { get; set; }
    public long? CleanedAtUnixMs { get; set; }
    public Guid JobId { get; set; }
    /// <summary>
    /// The one-based execution number within the durable job.
    /// </summary>
    public int AttemptNumber { get; set; }
    /// <summary>
    /// The policy/processing version used for this execution.
    /// </summary>
    public string PipelineVersion { get; set; } = "";
    /// <summary>
    /// The captured source, rendition plan and encoder configuration used to interpret the result.
    /// </summary>
    public string SettingsSnapshotJson { get; set; } = "{}";
    /// <summary>
    /// The generated, attempt-specific final output directory key.
    /// </summary>
    public string OutputPrefix { get; set; } = "";
    /// <summary>
    /// The final master-playlist key recorded when publication succeeds.
    /// </summary>
    public string? MasterPlaylistKey { get; set; }
    public long StartedAtUnixMs { get; set; }
    /// <summary>
    /// UTC completion time, left null while the attempt has no recorded terminal result.
    /// </summary>
    public long? CompletedAtUnixMs { get; set; }
    /// <summary>
    /// Recorded stage timings; these observations are not a controlled performance benchmark.
    /// </summary>
    public string? MetricsJson { get; set; }
    public string? ErrorCode { get; set; }
}

