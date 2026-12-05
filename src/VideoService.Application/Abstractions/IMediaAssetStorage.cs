using VideoService.Application.Playback;

namespace VideoService.Application.Abstractions;

public interface IMediaAssetStorage
{
    MediaAsset? Find(string storageKey, Guid attemptId);
}
