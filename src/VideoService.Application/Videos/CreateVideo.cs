using VideoService.Application.Abstractions;
using VideoService.Application.Errors;
using VideoService.Core;

namespace VideoService.Application.Videos;

public sealed class CreateVideo(IVideoStore videos)
{
    public async Task<Video> ExecuteAsync(string? title, CancellationToken cancellationToken, string? idempotencyKey = null)
    {
        title = title?.Trim();
     
        if (string.IsNullOrEmpty(title) || title.Length > 200)
            throw new VideoOperationException("invalid_title", FailureKind.Validation);

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        
        var video = new Video
        {
            Id = Guid.NewGuid(),
            Title = title,
            CreatedAtUnixMs = now,
            UpdatedAtUnixMs = now 
        };
       
        if (idempotencyKey is not null)
        {
            if (idempotencyKey.Length is < 1 or > 128 || idempotencyKey.Any(x => x < 33 || x > 126))
                throw new VideoOperationException("invalid_idempotency_key", FailureKind.Validation);
            video.CreateIdempotencyKey = idempotencyKey;
            return await videos.AddIdempotentAsync(video, cancellationToken);
        }

        await videos.AddAsync(video, cancellationToken);
        return video;
    }
}
