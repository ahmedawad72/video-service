using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Application.Operations;
using VideoService.Core;
using VideoService.Infrastructure.Hosting;
using VideoService.Infrastructure.Storage;

namespace VideoService.Infrastructure.Persistence.Queries;

internal sealed class ServiceOperationsReader(ServiceDbContext db, ServicePaths paths, WorkerPulseStore pulses) : IServiceOperationsReader
{
    public async Task<ServiceOperations> ReadAsync(CancellationToken cancellationToken)
    {
        var pulse = await pulses.ReadAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var nowMs = now.ToUnixTimeMilliseconds();
        var jobs = await db.Jobs.AsNoTracking().Where(job => job.Kind == JobKind.Transcode)
            .GroupBy(job => 1)
            .Select(group => new
            {
                Queued = group.Count(job => job.Status == JobStatus.Pending),
                Running = group.Count(job => job.Status == JobStatus.Running),
                Failed = group.Count(job => job.Status == JobStatus.Failed),
                OldestDue = group.Min(job => job.Status == JobStatus.Pending && job.AvailableAtUnixMs <= nowMs
                    ? (long?)job.AvailableAtUnixMs : null)
            }).SingleOrDefaultAsync(cancellationToken);

        var responsive = pulse is not null && pulse.RecordedAtUtc <= now &&
            now - pulse.RecordedAtUtc <= WorkerPulseStore.FreshnessWindow;
        long? queueAge = jobs?.OldestDue is { } available ? (nowMs - available) / 1000 : null;
        return new(responsive, pulse?.Activity, pulse?.RecordedAtUtc, jobs?.Queued ?? 0, jobs?.Running ?? 0,
            jobs?.Failed ?? 0, queueAge, ReadFreeBytes());
    }

    private long? ReadFreeBytes()
    {
        try { return new DriveInfo(Path.GetPathRoot(paths.MediaRoot)!).AvailableFreeSpace; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
    }
}
