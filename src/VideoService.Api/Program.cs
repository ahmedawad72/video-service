using System.Net;
using VideoService.Api.Configuration;
using VideoService.Core;
using VideoService.Infrastructure.Storage;
using VideoService.Infrastructure.Persistence;
using VideoService.Api.Security;

// Composition root: configure the host here and delegate HTTP behavior to controllers.
// IDE launches discover the solution from the binary location. An explicit root still takes precedence.
// Neither path depends on the shell's current working directory.
var serviceRoot = ServiceRootResolver.ResolveServiceRoot(
    Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT"), AppContext.BaseDirectory);
var paths = new ServicePaths(serviceRoot);
var configuredPort = Environment.GetEnvironmentVariable("VIDEO_SERVICE_PORT") ?? "5187";
if (!int.TryParse(configuredPort, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port)
    || port is < 1 or > 65535)
    throw new InvalidOperationException("VIDEO_SERVICE_PORT must be between 1 and 65535.");

// Serve the standalone test page from the build output beside the API assembly.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = "wwwroot"
});
// Bind explicitly to loopback. The host body limit is slightly above the source-file limit;
// VideoCatalog still counts received bytes instead of trusting Content-Length alone.
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(IPAddress.Loopback, port);
    options.Limits.MaxRequestBodySize = options.ApplicationServices.GetRequiredService<MediaWorkLimits>().MaxUploadBytes + 65536;
});
// Keep structured logs and include worker correlation scopes, while suppressing SQL command noise.
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
builder.Services.AddVideoServiceDependencies(paths);
if (Environment.GetEnvironmentVariable("VIDEO_SERVICE_MODE") == "integration")
    builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
var app = builder.Build();

// Schema changes require an explicit setup command. Normal startup only checks readiness.
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    await DatabaseSetup.ApplyDatabaseMigrationsAsync(paths);
    app.Logger.LogInformation("Setup completed for role {Role}", "API");
    return;
}

app.UseVideoServiceHttpPipeline(includeLocalTestPage: true);
app.MapControllers();
// Liveness answers whether the host responds; readiness probes the configured API dependencies.
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });
var workerMode = string.Equals(Environment.GetEnvironmentVariable("VIDEO_SERVICE_WORKER_MODE"), "external",
    StringComparison.OrdinalIgnoreCase) ? "external" : "hosted";
app.Logger.LogInformation("Starting API; worker={WorkerMode}; protected access={ProtectedAccess}",
    workerMode, app.Services.GetRequiredService<IntegrationAccess>().Enabled);
await app.RunAsync();
