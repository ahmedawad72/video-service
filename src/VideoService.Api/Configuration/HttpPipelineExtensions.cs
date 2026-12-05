using VideoService.Api.Middleware;
using VideoService.Api.Routing;
using VideoService.Api.Security;

namespace VideoService.Api.Configuration;

internal static class HttpPipelineExtensions
{
    public static void UseVideoServiceHttpPipeline(this IApplicationBuilder app, bool includeLocalTestPage)
    {
        app.UseMiddleware<ApiExceptionMiddleware>();

        // صفحة الاختبار محلية. الفيديوهات تُقدّم من خلال MediaController بعد التحقق من النشر.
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
