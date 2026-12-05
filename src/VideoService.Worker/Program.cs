using VideoService.Infrastructure;
using VideoService.Infrastructure.Storage;

var root = ServiceRootResolver.ResolveServiceRoot(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT"), AppContext.BaseDirectory);
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
builder.Services.AddInfrastructure(new ServicePaths(root)).AddProcessingHost();
await builder.Build().RunAsync();
