namespace VideoService.Application.Operations;

public sealed record ServiceOperations(bool WorkerResponsive, string? WorkerActivity, DateTimeOffset? LastWorkerPulseAtUtc,
    int QueuedTranscodes, int RunningTranscodes, int FailedTranscodes, long? OldestDueTranscodeAgeSeconds, long? MediaVolumeFreeBytes);
