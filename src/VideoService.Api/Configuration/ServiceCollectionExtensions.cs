using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

using VideoService.Infrastructure.Storage;
using VideoService.Application.Videos;
using VideoService.Application.Uploads;
using VideoService.Application.Playback;
using VideoService.Application.Processing;

using VideoService.Infrastructure;
using VideoService.Api.Security;
using VideoService.Api.Mapping;

namespace VideoService.Api.Configuration;


internal static class ServiceCollectionExtensions
{
    public static IServiceCollection AddVideoServiceDependencies(this IServiceCollection services, ServicePaths paths)
    {
        services.AddInfrastructure(paths);
        var access = IntegrationAccessOptions.Load();
        services.AddSingleton(new IntegrationAccess(access, TimeProvider.System));
        services.AddScoped<ManagementAccessFilter>();
        services.AddCors(options => options.AddPolicy(IntegrationAccessOptions.PlaybackCorsPolicy, policy =>
            policy.WithOrigins(access?.PlaybackOrigins ?? []).WithMethods("GET", "HEAD").WithHeaders("Range")
                .WithExposedHeaders("Content-Range", "Accept-Ranges")));
        
        services.AddControllers()
            .AddJsonOptions(options => options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = context => new BadRequestObjectResult(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = PublicFailureMessages.For("invalid_request"),
                    Extensions = { ["code"] = "invalid_request", ["traceId"] = context.HttpContext.TraceIdentifier }
                })
                { ContentTypes = { "application/problem+json" } };
            });
        
        services.AddScoped<CreateVideo>();
        services.AddScoped<UploadVideo>();
        services.AddScoped<GetVideoStatus>();
        services.AddScoped<ListVideos>();
        services.AddScoped<GetPublishedMedia>();
        services.AddScoped<GetVideoPlayback>();
        services.AddScoped<RetryVideo>();
        services.AddScoped<DeleteVideo>();

        if (!string.Equals(Environment.GetEnvironmentVariable("VIDEO_SERVICE_WORKER_MODE"), "external", StringComparison.OrdinalIgnoreCase))
            services.AddProcessingHost();
        return services;
    }

}
