namespace VideoService.Core;

/// <summary>
/// Identifies the purpose of a durable job.
/// </summary>
/// <remarks>
/// M1 executes Transcode jobs. Cleanup is reserved in the persistence model for a later implementation.
/// </remarks>
public enum JobKind
{
    Transcode,
    Cleanup,
}

