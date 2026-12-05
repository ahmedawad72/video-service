using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VideoService.Application.Abstractions;
using VideoService.Application.Processing;
using VideoService.Infrastructure.Health;

namespace VideoService.Infrastructure.Hosting;

public sealed class ProcessingWorker(IServiceScopeFactory scopes, WorkerPulseStore pulses, ILogger<ProcessingWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollWhenUnavailable = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PollWhenIdle = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan PulseInterval = TimeSpan.FromSeconds(5);
    private volatile string activity = "starting";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var pulseLifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var pulseTask = PublishPulseAsync(pulseLifetime.Token);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TimeSpan nextPoll;
                try { nextPoll = await RunCycleAsync(stoppingToken); }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    activity = "degraded";
                    logger.LogWarning(error, "Worker cycle failed");
                    nextPoll = PollWhenUnavailable;
                }
                await Task.Delay(nextPoll, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            pulseLifetime.Cancel();
            await pulseTask;
        }
    }

    private async Task PublishPulseAsync(CancellationToken stoppingToken)
    {
        // تظل إشارة liveness متجددة أثناء أي FFmpeg طويل، وهي منفصلة عن Lease الخاصة بالـJob.
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await pulses.PublishAsync(activity, stoppingToken); }
                catch (IOException error) { logger.LogDebug(error, "Worker pulse could not be written"); }
                catch (UnauthorizedAccessException error) { logger.LogDebug(error, "Worker pulse could not be written"); }
                await Task.Delay(PulseInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task<TimeSpan> RunCycleAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;

        var readiness = await services.GetRequiredService<ApiReadiness>().CheckHealthAsync(new(), token);
        if (readiness.Status != HealthStatus.Healthy)
        {
            activity = "unavailable";
            return PollWhenUnavailable;
        }

        await services.GetRequiredService<IRecoveryMaintenance>().RunAsync(token);
        if (!await services.GetRequiredService<IProcessingReadiness>().IsReadyAsync(token)) 
        {
            activity = "unavailable";
            return PollWhenUnavailable;
        }

        var job = await services.GetRequiredService<IJobStore>().ClaimNextPendingTranscodeJobAsync(token);  
        if (job is null) 
        {
            activity = "idle";
            return PollWhenIdle;
        }

        activity = "processing";
        using var correlation = logger.BeginScope(new Dictionary<string, object> { ["videoId"] = job.VideoId, ["jobId"] = job.JobId, ["attemptId"] = job.AttemptId });
        await services.GetRequiredService<ProcessVideoJob>().ExecuteAsync(job, token);
        return TimeSpan.Zero;
    }
}
