using Microsoft.EntityFrameworkCore;
using VideoService.Core;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Persistence.Recovery;

public sealed class UploadRecovery(ServiceDbContext db, OwnedMediaCleanup storage)
{
    public async Task RunAsync(CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var uploads = await db.Uploads.AsNoTracking().Where(x => x.State == UploadState.Receiving && x.LeaseExpiresAtUnixMs <= now)
            .Take(50).ToListAsync(token);
        foreach (var upload in uploads)
        {
            await using var tx = await db.Database.BeginTransactionAsync(token);
            var changed = await db.Uploads.Where(x => x.Id == upload.Id && x.State == UploadState.Receiving && x.LeaseExpiresAtUnixMs <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, UploadState.Abandoned), token);
            if (changed != 1) continue;
            await db.Videos.Where(x => x.Id == upload.VideoId && x.State == VideoState.Uploading && x.SourceStorageKey == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, VideoState.Created).SetProperty(x => x.Revision, x => x.Revision + 1)
                    .SetProperty(x => x.UpdatedAtUnixMs, now), token);
            await tx.CommitAsync(token);
        }
        // بعد commit فقط؛ حتى لو فشل الحذف يظل Abandoned قابلاً لتنظيف لاحق.
        var abandoned = await db.Uploads.AsNoTracking().Where(x => x.State == UploadState.Abandoned && x.CleanedAtUnixMs == null).Take(50).ToListAsync(token);
        foreach (var upload in abandoned)
        {
            storage.DeleteUpload(upload.VideoId, upload.Id);
            await db.Uploads.Where(x => x.Id == upload.Id && x.State == UploadState.Abandoned)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CleanedAtUnixMs, now), token);
        }
    }
}
