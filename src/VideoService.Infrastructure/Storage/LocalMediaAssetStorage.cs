using VideoService.Application.Abstractions;

using VideoService.Application.Playback;
using VideoService.Core;
namespace VideoService.Infrastructure.Storage;

public sealed class LocalMediaAssetStorage(ServicePaths paths) : IMediaAssetStorage
{
    public MediaAsset? Find(string storageKey, Guid attemptId)
    {
        var file = paths.ResolveRelative(storageKey); 
        if (!File.Exists(file))
            return null;
        
        var info = new FileInfo(file);
        
        return new MediaAsset(file, storageKey.EndsWith(".m3u8", StringComparison.Ordinal)
            ? "application/vnd.apple.mpegurl" : "video/mp2t", info.LastWriteTimeUtc,
            $"\"{attemptId:N}-{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}\"");
    }
}
