using VideoService.Application.Processing;
namespace VideoService.Application.Abstractions;
public interface IJobHeartbeat { Task RunAsync(ClaimedJob job, CancellationToken token); }
