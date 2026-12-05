using System.Text.RegularExpressions;
using VideoService.Application.Abstractions;
using VideoService.Application.Errors;

namespace VideoService.Application.Playback;

// السماح بالوصول يعتمد على PublishedAttemptId، وليس مجرد وجود ملف على القرص.
public sealed partial class GetPublishedMedia(IVideoStore videos, IPublishedMediaReader reader, IMediaAssetStorage storage)
{
    public async Task<MediaAsset> ExecuteAsync(Guid id, string? asset, CancellationToken cancellationToken)
    {
        var video = await videos.FindAsync(id, cancellationToken)
            ?? throw new VideoOperationException("video_not_found", FailureKind.NotFound);
        PlaybackAvailability.EnsureReady(video.State);
        if (video.PublishedAttemptId is not { } attemptId)
            throw PlaybackAvailability.NotReady();
        if (asset is null || !AllowedAsset().IsMatch(asset)) throw MissingAsset();

        var key = await reader.FindAssetKeyAsync(id, attemptId, asset, cancellationToken)
            ?? throw MissingAsset();
        return storage.Find(key, attemptId) ?? throw MissingAsset();
    }

    private static VideoOperationException MissingAsset() => new("asset_not_found", FailureKind.NotFound);

    [GeneratedRegex("\\A(master\\.m3u8|(?:r360|r480|r720|native)/(?:index\\.m3u8|segment_[0-9]{5}\\.ts))\\z", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedAsset();
}
