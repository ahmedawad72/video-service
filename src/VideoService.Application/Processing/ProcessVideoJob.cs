using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VideoService.Application.Abstractions;
using VideoService.Core;

namespace VideoService.Application.Processing;
public sealed class ProcessVideoJob(IJobStore store, ISourceProbe probe, IHlsEncoder encoder, IHlsOutputValidator validator, IProcessingStorage storage, ILogger<ProcessVideoJob> logger,
    IJobHeartbeat? heartbeat = null, MediaWorkLimits? limits = null)
{
    private static readonly JsonSerializerOptions MetricsJson = new(JsonSerializerDefaults.Web);

    public async Task ExecuteAsync(ClaimedJob job, CancellationToken stoppingToken)
    {
        // One budget covers the entire attempt, including validation; per-tool limits do not extend it.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        budget.CancelAfter((limits ?? MediaWorkLimits.Default).ProcessingTimeout);
        try
        {
            await RunAttemptAsync(job, budget);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Processing interrupted by shutdown; lease expiry will recover the job");
            throw;
        }
        catch (Exception ex)
        {
            var code = ex switch { MediaFailure media => media.Code, OperationCanceledException => "processing_timeout", _ => "processing_failed" };

            logger.LogWarning(ex, "Processing failed: {Code}; diagnostic={Diagnostic}", code, ex.Data["stderr"]);

            // Try to record the failure even after the processing budget expired.
            // JobStore still checks ownership, so a stale attempt cannot overwrite another owner's result.
            await store.MarkProcessingJobFailedAsync(job, code, CancellationToken.None);
        }
    }

    private async Task RunAttemptAsync(ClaimedJob job, CancellationTokenSource budget)
    {
        var pipeline = RunPipelineAsync(job, budget.Token);
        Task? renewal = null;
        try
        {
            renewal = heartbeat?.RunAsync(job, budget.Token);
            if (renewal is not null && await Task.WhenAny(pipeline, renewal) == renewal)
                await renewal;
            await pipeline;
        }
        finally
        {
            budget.Cancel();
            await ObserveDuringCleanupAsync(pipeline);
            if (renewal is not null) await ObserveDuringCleanupAsync(renewal);
        }
    }

    private static async Task ObserveDuringCleanupAsync(Task task)
    {
        try { await task; }
        catch (Exception) { /* The original pipeline failure is handled by ExecuteAsync. */ }
    }

    private async Task RunPipelineAsync(ClaimedJob job, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var source = await probe.ProbeAndValidateSourceAsync(job.SourceKey, token);
        var probeMs = watch.ElapsedMilliseconds;
        var specs = MediaPolicy.SelectRenditionsForSource(source);
        await store.SaveProcessingPlanSnapshotAsync(job, source, specs, token);

        // Each attempt gets its own work directory so partial outputs cannot overwrite published content.
        var work = storage.GetWorkKey(job);
        await store.UpdateProcessingStageAsync(job, ProcessingStage.Transcoding, token);
        var stageStart = watch.ElapsedMilliseconds;
        await encoder.EncodeHlsRenditionsAsync(job.SourceKey, work, source, specs, token);
        var transcodeMs = watch.ElapsedMilliseconds - stageStart;
        await store.UpdateProcessingStageAsync(job, ProcessingStage.Validating, token);
        stageStart = watch.ElapsedMilliseconds;
        IReadOnlyList<EncodedRendition> outputs;
        try
        {
            outputs = await validator.ValidateHlsOutputsAndWriteMasterPlaylistAsync(work, job.OutputPrefix, source, specs, token);
        }
        catch (MediaFailure error) when (error.Code is "invalid_media" or "encoder_failed")
        {
            // Tool failures while inspecting generated files describe an invalid output, not an invalid source.
            logger.LogWarning(error, "Generated HLS validation failed: {Code}; diagnostic={Diagnostic}",
                error.Code, error.Data["stderr"]);
            throw new MediaFailure("output_validation_failed");
        }
        var validationMs = watch.ElapsedMilliseconds - stageStart;
        var publishStart = watch.ElapsedMilliseconds;
        await store.UpdateProcessingStageAsync(job, ProcessingStage.Publishing, token);
        storage.MoveValidatedOutputs(work, job.OutputPrefix);
        var elapsedBeforeCommit = watch.ElapsedMilliseconds;
        var timings = new ProcessingTimings(probeMs, transcodeMs, validationMs, elapsedBeforeCommit - publishStart, elapsedBeforeCommit);
        var published = await store.CommitValidatedHlsPublicationAsync(job, source, outputs, JsonSerializer.Serialize(timings, MetricsJson), token);

        if (!published) throw new MediaFailure("job_ownership_lost");
        var elapsedAfterCommit = watch.ElapsedMilliseconds;
        var completedTimings = timings with { PublishMs = elapsedAfterCommit - publishStart, ReadyProcessingMs = elapsedAfterCommit };
        logger.LogInformation("Processing completed; published={Published}; timings={Timings}", published,
            JsonSerializer.Serialize(completedTimings, MetricsJson));
    }
}
