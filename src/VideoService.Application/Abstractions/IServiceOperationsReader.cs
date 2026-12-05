using VideoService.Application.Operations;

namespace VideoService.Application.Abstractions;

public interface IServiceOperationsReader
{
    Task<ServiceOperations> ReadAsync(CancellationToken cancellationToken);
}
