namespace VideoService.Core;

/// <summary>
/// Describes the outcome of a single upload reservation.
/// </summary>
/// <remarks>
/// Receiving means an attempt owns an active upload. Finalized means the source and processing job were
/// committed. Abandoned means an owned reservation was released after failure.
/// </remarks>
public enum UploadState
{
    Receiving,
    Finalized,
    Abandoned,
}

