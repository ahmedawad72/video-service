namespace VideoService.Application.Abstractions;
public interface IRecoveryMaintenance { Task RunAsync(CancellationToken token); }
