using VideoService.Application.Processing;
using VideoService.Core;

namespace VideoService.Application.Abstractions;

public interface IHlsOutputValidator
{
    Task<IReadOnlyList<EncodedRendition>> ValidateHlsOutputsAndWriteMasterPlaylistAsync(string workKey, string outputPrefix, SourceInfo source, IReadOnlyList<RenditionSpec> specs, CancellationToken cancellationToken);
}
