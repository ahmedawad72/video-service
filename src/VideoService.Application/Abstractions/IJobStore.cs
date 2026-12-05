using VideoService.Application.Processing;
using VideoService.Core;

namespace VideoService.Application.Abstractions;

// حدود الـdurable queue؛ كل كتابة تعيد التحقق من Lease داخل Database.
public interface IJobStore
{
    Task<ClaimedJob?> ClaimNextPendingTranscodeJobAsync(CancellationToken cancellationToken);
    Task SaveProcessingPlanSnapshotAsync(ClaimedJob job, SourceInfo source, IReadOnlyList<RenditionSpec> renditions, CancellationToken cancellationToken);
    Task UpdateProcessingStageAsync(ClaimedJob job, ProcessingStage stage, CancellationToken cancellationToken);
    Task<bool> CommitValidatedHlsPublicationAsync(ClaimedJob job, SourceInfo source, IReadOnlyList<EncodedRendition> renditions, string metricsJson, CancellationToken cancellationToken);
    Task MarkProcessingJobFailedAsync(ClaimedJob job, string code, CancellationToken cancellationToken);
}
