using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Core;
using VideoService.Application.Errors;
using Microsoft.Data.Sqlite;
namespace VideoService.Infrastructure.Persistence.Stores;

public sealed class VideoStore(ServiceDbContext db) : IVideoStore
{
    public async Task AddAsync(Video video, CancellationToken cancellationToken)
    {
        db.Videos.Add(video);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<Video?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Videos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<Video> AddIdempotentAsync(Video video, CancellationToken cancellationToken)
    {
        var existing =
            await db.Videos.AsNoTracking().SingleOrDefaultAsync(x => x.CreateIdempotencyKey == video.CreateIdempotencyKey, cancellationToken);
        
        if (existing is not null) 
            return Verify(existing, video);
        
        try 
        { 
            await AddAsync(video, cancellationToken);
            return video; 
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            db.ChangeTracker.Clear();
          
            existing = await db.Videos.AsNoTracking().SingleOrDefaultAsync(x => x.CreateIdempotencyKey == video.CreateIdempotencyKey, cancellationToken);
            
            if (existing is null)
                throw;
            
            return Verify(existing, video);
        }
    }
    private static Video Verify(Video existing, Video proposed) 
        => existing.Title == proposed.Title ? existing :
        throw new VideoOperationException("idempotency_conflict", FailureKind.Conflict);
}
