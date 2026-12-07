using VideoService.Api.Middleware;
using VideoService.Api.Routing;
using VideoService.Api.Security;

namespace VideoService.Api.Configuration;

internal static class HttpPipelineExtensions
{
    public static void UseVideoServiceHttpPipeline(this IApplicationBuilder app, bool includeLocalTestPage)
    {
        app.UseMiddleware<ApiExceptionMiddleware>();

        if (includeLocalTestPage && !app.ApplicationServices.GetRequiredService<IntegrationAccess>().Enabled)
        {
            app.UseDefaultFiles();
            app.UseStaticFiles();
        }

        app.UseRouting();
        app.UseWhen(context => context.Request.Path.StartsWithSegments("/" + VideoRoutes.Media),
            media => media.UseCors(IntegrationAccessOptions.PlaybackCorsPolicy));
    }
}
