using VideoService.Core;

namespace VideoService.Application.Abstractions;

public interface ISourceProbe
{
    Task<SourceInfo> ProbeAndValidateSourceAsync(string sourceKey, CancellationToken cancellationToken);
}
