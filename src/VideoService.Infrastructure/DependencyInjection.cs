using VideoService.Infrastructure.Persistence.Recovery;
using VideoService.Infrastructure.Hosting;
using VideoService.Application.Processing;
using VideoService.Application.Abstractions;

using VideoService.Infrastructure.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Persistence.Stores;
using VideoService.Infrastructure.Persistence.Queries;
using VideoService.Infrastructure.Storage;
using VideoService.Infrastructure.Media;
using VideoService.Infrastructure.Health;
namespace VideoService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, ServicePaths paths)
    {
        services.AddSingleton(paths);
        services.AddSingleton(MediaWorkLimitsConfiguration.ReadFromEnvironment());
        services.AddScoped<OwnedMediaCleanup>();
        services.AddScoped<IVideoLifecycleStore, VideoLifecycleStore>();
        services.AddScoped<JobRecovery>();
        services.AddScoped<UploadRecovery>();
        services.AddScoped<CleanupJobs>();
        services.AddScoped<IRecoveryMaintenance, RecoveryMaintenance>();
        services.AddSingleton<IJobHeartbeat, JobHeartbeat>();
        services.AddScoped<ProcessVideoJob>();
        services.AddScoped<ApiReadiness>();
        services.AddDbContext<ServiceDbContext>(options => options.UseSqlite(paths.ConnectionString));
        services.AddHealthChecks().AddCheck<ApiReadiness>("api_dependencies", tags: ["ready"]);
        services.AddScoped<IVideoStore, VideoStore>();
        services.AddScoped<IUploadStore, UploadStore>();
        services.AddScoped<IUploadSourceStorage, LocalUploadSourceStorage>();
        services.AddScoped<IVideoStatusReader, VideoStatusReader>();
        services.AddScoped<IVideoListReader, VideoListReader>();
        services.AddScoped<IPublishedMediaReader, PublishedMediaReader>();
        services.AddScoped<IMediaAssetStorage, LocalMediaAssetStorage>();
        services.AddScoped<IJobStore, JobStore>();
        services.AddScoped<IProcessingStorage, LocalProcessingStorage>();
        services.AddScoped<IProcessingReadiness, ProcessingReadiness>();
        services.AddSingleton<WorkerPulseStore>();
        services.AddScoped<IServiceOperationsReader, ServiceOperationsReader>();
        services.AddSingleton<MediaToolRunner>();
        services.AddSingleton<MediaToolPreflight>();
        services.AddScoped<ISourceProbe, SourceProbe>();
        services.AddScoped<IHlsEncoder, HlsEncoder>();
        services.AddScoped<IHlsOutputValidator, HlsOutputValidator>();
        return services;
    }
    public static IServiceCollection AddProcessingHost(this IServiceCollection services)
    {
        services.AddHostedService<ProcessingWorker>();
        return services;
    }
}
