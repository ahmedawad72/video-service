using VideoService.Application.Abstractions;

using VideoService.Core;
using Microsoft.EntityFrameworkCore;
namespace VideoService.Infrastructure.Persistence.Queries;
// Verify attempt ownership and registered renditions before resolving a storage key.
// يتحقق من ارتباط Attempt بالفيديو وبـSucceeded Job قبل إرجاع مفتاح الملف.
public sealed class PublishedMediaReader(ServiceDbContext db) : IPublishedMediaReader
{
    public async Task<string?> FindAssetKeyAsync(Guid videoId, Guid attemptId, string asset, CancellationToken cancellationToken)
    {
        var attempt = await db.Attempts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == attemptId &&
            db.Jobs.Any(j => j.Id == x.JobId && j.VideoId == videoId && j.Status == JobStatus.Succeeded), cancellationToken);
        if (attempt is null) return null;
        if (asset != "master.m3u8")
        {
            var variant = asset.Split('/')[0];
            if (!await db.Renditions.AnyAsync(x => x.AttemptId == attemptId &&
                x.PlaylistKey == attempt.OutputPrefix + "/" + variant + "/index.m3u8", cancellationToken)) return null;
        }
        return attempt.OutputPrefix + "/" + asset;
    }
}
