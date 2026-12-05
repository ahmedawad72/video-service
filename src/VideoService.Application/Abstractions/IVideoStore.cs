using VideoService.Core;

namespace VideoService.Application.Abstractions;

public interface IVideoStore
{
    Task AddAsync(Video video, CancellationToken cancellationToken);
    Task<Video> AddIdempotentAsync(Video video, CancellationToken cancellationToken);
    Task<Video?> FindAsync(Guid id, CancellationToken cancellationToken);
}
