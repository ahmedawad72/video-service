namespace VideoService.Infrastructure.Hosting;

internal sealed record WorkerPulse(DateTimeOffset RecordedAtUtc, string Activity);
