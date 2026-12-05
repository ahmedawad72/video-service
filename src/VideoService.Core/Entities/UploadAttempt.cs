namespace VideoService.Core;

/// <summary>
/// Tracks one reservation for receiving a video's source bytes.
/// </summary>
/// <remarks>
/// Temporary and final keys are generated from server-side identifiers. The lease limits ownership of
/// finalization; interrupted-process reconciliation remains a later milestone.
/// </remarks>
public sealed class UploadAttempt
{
    public Guid Id { get; set; }
    public long? CleanedAtUnixMs { get; set; }
    public Guid VideoId { get; set; }
    public UploadState State { get; set; }
    /// <summary>
    /// The generated key for the partially received file, which must never be exposed for playback.
    /// </summary>
    public string TemporaryKey { get; set; } = "";
    /// <summary>
    /// The generated key used after the upload completes and the temporary file is renamed.
    /// </summary>
    public string FinalSourceKey { get; set; } = "";
    public long StartedAtUnixMs { get; set; }
    /// <summary>
    /// The upload ownership deadline; finalization checks this after receiving the last byte.
    /// </summary>
    public long LeaseExpiresAtUnixMs { get; set; }
    /// <summary>
    /// The byte count persisted when this upload attempt is finalized.
    /// </summary>
    public long BytesReceived { get; set; }
}

