namespace VideoService.Core;

/// <summary>
/// Describes the persisted lifecycle of a video record.
/// </summary>
/// <remarks>
/// The M1 path is Created, Uploading, Queued, Processing, then Ready or Failed. Deleting and Deleted
/// are reserved for the later deletion flow.
/// </remarks>
public enum VideoState
{
    Created,
    Uploading,
    Queued,
    Processing,
    Ready,
    Failed,
    Deleting,
    Deleted,
}

