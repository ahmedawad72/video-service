using VideoService.Application.Abstractions;

using VideoService.Application.Videos;

using VideoService.Core;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace VideoService.Infrastructure.Persistence.Queries;

public sealed class VideoStatusReader(ServiceDbContext db) : IVideoStatusReader
{
    public async Task<VideoStatus?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (video is null) return null;

        // Read the latest execution attempt for diagnostic state, even if no output was published.
        var attempt = await db.Attempts.AsNoTracking().Where(x => db.Jobs.Any(j => j.Id == x.JobId && j.VideoId == id))
            .OrderByDescending(x => x.StartedAtUnixMs).ThenByDescending(x => x.AttemptNumber)
            .ThenByDescending(x => x.Id).FirstOrDefaultAsync(cancellationToken);

        // PublishedAttemptId selects visible output. Merely finding files or an older attempt is insufficient.
        var renditions = video.PublishedAttemptId.HasValue
            ? await db.Renditions
                            .AsNoTracking()
                            .Where(x => x.AttemptId == video.PublishedAttemptId)
                            .OrderBy(x => x.Width)
                            .Select(x => new RenditionSize(x.Width, x.Height)).ToArrayAsync(cancellationToken): [];

        var source = video.SourceInfoJson is null ? null : JsonSerializer.Deserialize<SourceInfo>(
            video.SourceInfoJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        return new VideoStatus(video.Id, video.Title, video.State, video.Stage,
            attempt?.AttemptNumber, source, renditions, attempt?.ErrorCode,
            DateTimeOffset.FromUnixTimeMilliseconds(video.CreatedAtUnixMs).UtcDateTime,
            DateTimeOffset.FromUnixTimeMilliseconds(video.UpdatedAtUnixMs).UtcDateTime);
    }
}
