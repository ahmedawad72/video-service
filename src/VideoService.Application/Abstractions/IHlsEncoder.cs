using VideoService.Core;

namespace VideoService.Application.Abstractions;

public interface IHlsEncoder
{
    Task EncodeHlsRenditionsAsync(string sourceKey, string workKey, SourceInfo source, IReadOnlyList<RenditionSpec> renditions, CancellationToken cancellationToken);
}
