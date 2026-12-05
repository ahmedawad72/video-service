namespace VideoService.Application.Abstractions;

public interface IPublishedMediaReader
{
    Task<string?> FindAssetKeyAsync(Guid videoId, Guid attemptId, string asset, CancellationToken cancellationToken);
}
