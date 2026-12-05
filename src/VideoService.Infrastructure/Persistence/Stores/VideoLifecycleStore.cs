using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Application.Errors;
using VideoService.Core;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Persistence.Stores;

public sealed class VideoLifecycleStore(ServiceDbContext db, OwnedMediaCleanup storage) : IVideoLifecycleStore
{
    public async Task<Video> RequestRetryAsync(Guid id, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var video = await FindAsync(id, token);
        if (video.State is VideoState.Queued or VideoState.Processing) return video;
        if (video.State != VideoState.Failed) throw Conflict("invalid_video_state");

        var error = await db.Jobs.FromSqlInterpolated($"SELECT * FROM ProcessingJobs WHERE VideoId = {id} AND Kind = 'Transcode' ORDER BY rowid DESC LIMIT 1")
            .Select(x => x.ErrorCode).FirstOrDefaultAsync(token);

        if (!ProcessingFailurePolicy.IsRetryable(error))
            throw new VideoOperationException("retry_not_allowed", FailureKind.Unprocessable);
        if (video.SourceStorageKey is null || !storage.SourceExists(video.SourceStorageKey)) 
            throw Conflict("source_unavailable");
        
        await TransitionAsync(video, VideoState.Queued, token);
        
        db.Jobs.Add(NewJob(id, JobKind.Transcode));
        
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        video.State = VideoState.Queued;
        return video;
    }
    public async Task<Video> RequestDeleteAsync(Guid id, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var video = await FindAsync(id, token);
     
        if (video.State == VideoState.Deleted)
            return video;
        
        if (video.State == VideoState.Deleting)
        {
            if (!await db.Jobs.AnyAsync(x => 
                    x.VideoId == id &&
                    x.Kind == JobKind.Cleanup &&
                    (x.Status == JobStatus.Pending || x.Status == JobStatus.Running), token))
            {
                db.Jobs.Add(NewJob(id, JobKind.Cleanup));
                await db.SaveChangesAsync(token);
                await tx.CommitAsync(token);
            }
            return video;
        }
      
        if (video.State is VideoState.Uploading or VideoState.Queued or VideoState.Processing) 
            throw Conflict("video_busy");
        
        await TransitionAsync(video, VideoState.Deleting, token);
        db.Jobs.Add(NewJob(id, JobKind.Cleanup));
        
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        
        video.State = VideoState.Deleting;
        return video;
    }
    private async Task TransitionAsync(Video video, VideoState state, CancellationToken token)
    {
        var now = Now();
        
        var count = await db.Videos.Where(x => x.Id == video.Id && x.State == video.State && x.Revision == video.Revision)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, state).SetProperty(x => x.Stage, (ProcessingStage?)null)
                .SetProperty(x => x.Revision, x => x.Revision + 1).SetProperty(x => x.UpdatedAtUnixMs, now), token);
        
        if (count != 1)
            throw Conflict("invalid_video_state");
    }
    private async Task<Video> FindAsync(Guid id, CancellationToken token)
        => await db.Videos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token)
        ?? throw new VideoOperationException("video_not_found", FailureKind.NotFound);
    private static VideoOperationException Conflict(string code) 
        => new(code, FailureKind.Conflict);
    private static long Now()
        => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static ProcessingJob NewJob(Guid id, JobKind kind) 
        => new() { Id = Guid.NewGuid(), VideoId = id, Kind = kind, AvailableAtUnixMs = Now() };
}
