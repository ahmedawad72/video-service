using VideoService.Core;
namespace VideoService.Application.Abstractions;
public interface IVideoLifecycleStore
{
    Task<Video> RequestRetryAsync(Guid id, CancellationToken token);
    Task<Video> RequestDeleteAsync(Guid id, CancellationToken token);
}
