namespace VideoService.Core;

/// <summary>
/// Identifies the current step while a video is Processing.
/// </summary>
/// <remarks>
/// Stages describe work being performed rather than an overall completion percentage. The stage is
/// cleared when the video becomes Ready or Failed.
/// </remarks>
public enum ProcessingStage
{
    Probing,
    Transcoding,
    Validating,
    Publishing,
}

