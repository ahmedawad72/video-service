using Microsoft.EntityFrameworkCore;
using VideoService.Application.Abstractions;
using VideoService.Application.Videos;
using VideoService.Core;
namespace VideoService.Infrastructure.Persistence.Queries;

public sealed class VideoListReader(ServiceDbContext db) : IVideoListReader
{
    public async Task<IReadOnlyList<VideoListItem>> ReadAsync(VideoState? state, int count, long? afterTime, Guid? afterId, CancellationToken token)
    {
        // SQLite يخزن Guid كنص؛ المقارنة المعلمة تتطابق مع ORDER BY وتغطي تساوي timestamp.
        var query = afterTime.HasValue
            ? db.Videos.FromSqlInterpolated($"SELECT * FROM Videos WHERE CreatedAtUnixMs > {afterTime.Value} OR (CreatedAtUnixMs = {afterTime.Value} AND Id > {afterId})")
            : db.Videos.AsQueryable();
        if (state.HasValue) query = query.Where(x => x.State == state.Value);
        return await query.AsNoTracking().OrderBy(x => x.CreatedAtUnixMs).ThenBy(x => x.Id).Take(count)
            .Select(x => new VideoListItem(x.Id, x.Title, x.State, x.CreatedAtUnixMs)).ToArrayAsync(token);
    }
}
