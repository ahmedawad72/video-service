namespace VideoService.Core;
public static class ProcessingFailurePolicy
{
    public static bool IsRetryable(string? code) => code is "processing_failed" or "encoder_failed" or "processing_timeout" or "worker_interrupted";
    public static long BackoffMilliseconds(int attempt) => Math.Min(60_000, 2_000L * (1L << Math.Clamp(attempt - 1, 0, 5)));
}
