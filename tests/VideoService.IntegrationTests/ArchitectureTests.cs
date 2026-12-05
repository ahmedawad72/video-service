using System.Reflection;
using VideoService.Application.Uploads;
using VideoService.Core;
using VideoService.Infrastructure.Storage;
using Xunit;

namespace VideoService.IntegrationTests;

public sealed class ArchitectureTests
{
    [Fact]
    public void InnerLayersDoNotReferenceInfrastructureOrHttpOrEf()
    {
        foreach (var assembly in new[] { typeof(Video).Assembly, typeof(UploadVideo).Assembly })
        {
            var references = assembly.GetReferencedAssemblies().Select(x => x.Name!).ToArray();
            Assert.DoesNotContain(references, x => x.Contains("Infrastructure") || x.Contains("EntityFrameworkCore") || x.Contains("AspNetCore"));
        }
    }

    [Fact]
    public void CoreAndInfrastructureKeepProjectReferencesPointingInwards()
    {
        Assert.DoesNotContain(typeof(Video).Assembly.GetReferencedAssemblies(),
            reference => reference.Name!.StartsWith("VideoService.", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(ServicePaths).Assembly.GetReferencedAssemblies(),
            reference => reference.Name is "VideoService.Api" or "VideoService.Worker");
    }

    [Fact]
    public void EntityConfigurationSplitDoesNotChangeDatabaseModel()
    {
        var root = Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!;
        var paths = new VideoService.Infrastructure.Storage.ServicePaths(root);
        using var db = new VideoService.Infrastructure.Persistence.ServiceDbContext(
            Microsoft.EntityFrameworkCore.SqliteDbContextOptionsBuilderExtensions.UseSqlite(
                new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VideoService.Infrastructure.Persistence.ServiceDbContext>(), paths.ConnectionString).Options);
        Assert.False(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.HasPendingModelChanges(db.Database));
    }
}
