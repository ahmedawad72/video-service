using VideoService.Application.Videos;

namespace VideoService.Application.Abstractions;

public interface IVideoStatusReader
{
    Task<VideoStatus?> ReadAsync(Guid id, CancellationToken cancellationToken);
}
