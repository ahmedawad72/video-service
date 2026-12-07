namespace VideoService.Core;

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

