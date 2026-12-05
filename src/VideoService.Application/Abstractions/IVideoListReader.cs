using VideoService.Application.Videos;
using VideoService.Core;
namespace VideoService.Application.Abstractions;

public interface IVideoListReader
{
    Task<IReadOnlyList<VideoListItem>> ReadAsync(VideoState? state, int count, long? afterTime, Guid? afterId, CancellationToken token);
}
