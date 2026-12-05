namespace VideoService.Application.Abstractions;

public interface IProcessingReadiness
{
    Task<bool> IsReadyAsync(CancellationToken cancellationToken);
}
