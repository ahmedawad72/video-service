using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VideoService.Api.Configuration;
using VideoService.Api.Controllers;
using VideoService.Infrastructure.Storage;

internal static class EvaluationApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<int> RunAsync(string root, string fixtures)
    {
        // نفس تسجيل الـControllers والـMiddleware المستخدمة في التطبيق، بدون فتح TCP listener.
        var assembly = typeof(VideosController).Assembly;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = assembly.GetName().Name,
            ContentRootPath = root
        });
        builder.Logging.ClearProviders();
        builder.Services.AddVideoServiceDependencies(new ServicePaths(root));
        await using var app = builder.Build();
        app.UseVideoServiceHttpPipeline(includeLocalTestPage: false);
#pragma warning disable ASP0014
        app.UseEndpoints(endpoints => endpoints.MapControllers());
#pragma warning restore ASP0014
        var pipeline = ((IApplicationBuilder)app).Build();
        while (await Console.In.ReadLineAsync() is { } line)
        {
            using var document = JsonDocument.Parse(line);
            var request = document.RootElement;
            await Console.Out.WriteLineAsync(JsonSerializer.Serialize(await DispatchAsync(request), Json));
        }
        return 0;

        async Task<object> DispatchAsync(JsonElement request)
        {
            var id = request.GetProperty("id").GetInt32();
            try
            {
                await using var scope = app.Services.CreateAsyncScope();
                var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
                var responseFeature = new EvaluationResponseFeature();
                context.Features.Set<IHttpResponseFeature>(responseFeature);
                context.Request.Method = request.GetProperty("method").GetString()!;
                var target = request.GetProperty("path").GetString()!.Split('?', 2);
                context.Request.Path = target[0];
                if (target.Length == 2) context.Request.QueryString = new QueryString("?" + target[1]);
                context.Request.Scheme = "http";
                context.Request.Host = new HostString("localhost");
                context.Request.Protocol = "HTTP/1.1";
                if (request.TryGetProperty("headers", out var headers))
                    foreach (var header in headers.EnumerateObject())
                        context.Request.Headers[header.Name] = header.Value.ToString();
                using var body = OpenBody(request, fixtures);
                if (body is not null)
                {
                    context.Request.Body = body;
                    context.Request.ContentLength = body.Length;
                    context.Features.Set<IHttpRequestBodyDetectionFeature>(new BodyDetectionFeature(body.Length > 0));
                }
                using var response = new MemoryStream();
                context.Response.Body = response;
                await pipeline(context);
                await responseFeature.RunStartingCallbacksAsync();
                return new { id, status = context.Response.StatusCode, headers = context.Response.Headers
                    .ToDictionary(header => header.Key, header => header.Value.ToString()), body = response.ToArray() };
            }
            catch (Exception error)
            {
                return new { id, error = error.ToString() };
            }
        }
    }

    private static Stream? OpenBody(JsonElement request, string fixtureRoot)
    {
        if (request.TryGetProperty("fixture", out var element))
        {
            var name = element.GetString()!;
            if (name != Path.GetFileName(name) || !name.EndsWith(".mp4", StringComparison.Ordinal))
                throw new InvalidOperationException("The evaluation accepts only generated fixture filenames.");
            return File.OpenRead(new ServicePaths(fixtureRoot).ResolveRelative(name));
        }
        return request.TryGetProperty("body", out var body)
            ? new MemoryStream(Encoding.UTF8.GetBytes(body.GetString()!))
            : null;
    }

    private sealed record BodyDetectionFeature(bool CanHaveBody) : IHttpRequestBodyDetectionFeature;

    private sealed class EvaluationResponseFeature : HttpResponseFeature
    {
        private readonly Stack<(Func<object, Task> Callback, object State)> starting = new();

        public override void OnStarting(Func<object, Task> callback, object state) => starting.Push((callback, state));

        public async Task RunStartingCallbacksAsync()
        {
            // CORS يضيف الـHeaders عند بدء الرد في Kestrel. الـHarness يشغّل نفس الـCallbacks قبل قراءة الرد.
            while (starting.TryPop(out var callback))
                await callback.Callback(callback.State);
        }
    }
}
