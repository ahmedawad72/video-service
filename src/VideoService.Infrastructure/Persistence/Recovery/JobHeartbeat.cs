using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VideoService.Application.Abstractions;
using VideoService.Application.Processing;
using VideoService.Core;
using VideoService.Infrastructure.Persistence.Stores;
namespace VideoService.Infrastructure.Persistence.Recovery;

// Scope مستقل لكل heartbeat لأن DbContext الخاص بالـpipeline ليس thread-safe.
public sealed class JobHeartbeat(IServiceScopeFactory scopes) : IJobHeartbeat
{
    public async Task RunAsync(ClaimedJob job, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(token))
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ServiceDbContext>();
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var renewed = await db.Jobs.Where(x => x.Id == job.JobId && x.VideoId == job.VideoId && x.Status == JobStatus.Running &&
                    x.LeaseToken == job.Token && x.LeaseExpiresAtUnixMs > now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, now + JobStore.LeaseMilliseconds), token);
            if (renewed != 1) throw new MediaFailure("job_ownership_lost");
        }
    }
}
