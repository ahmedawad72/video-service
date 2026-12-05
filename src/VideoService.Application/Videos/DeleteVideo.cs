using VideoService.Application.Abstractions;
using VideoService.Core;
namespace VideoService.Application.Videos;
public sealed class DeleteVideo(IVideoLifecycleStore store)
{
    public Task<Video> ExecuteAsync(Guid id, CancellationToken token) => store.RequestDeleteAsync(id, token);
}
