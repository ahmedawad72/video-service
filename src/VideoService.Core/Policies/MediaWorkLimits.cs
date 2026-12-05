namespace VideoService.Core;

public sealed record MediaWorkLimits(long MaxUploadBytes, TimeSpan UploadTimeout, TimeSpan ProcessingTimeout)
{
    public static MediaWorkLimits Default { get; } = new(MediaPolicy.MaxUploadBytes, TimeSpan.FromMinutes(9),
        TimeSpan.FromSeconds(MediaPolicy.ProcessingTimeoutSeconds));
}
