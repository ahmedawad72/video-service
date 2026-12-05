using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Persistence.Stores;
using VideoService.Infrastructure.Storage;
using VideoService.Infrastructure.Media;
using VideoService.Application.Errors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VideoService.Core;

using Xunit;

namespace VideoService.IntegrationTests;

public sealed class SetupTests
{
    [Fact]
    public void RootDiscoveryUsesApplicationAncestors()
    {
        var paths = NewPaths();
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(Path.Combine(paths.Root, "VideoService.slnx"), "<Solution />");
        var applicationDirectory = Path.Combine(paths.Root, "src", "VideoService.Api", "bin", "Debug", "net10.0");
        Directory.CreateDirectory(applicationDirectory);

        Assert.Equal(paths.Root, ServiceRootResolver.ResolveServiceRoot(null, applicationDirectory));
    }

    [Fact]
    public void ExplicitRootOverridesApplicationLocation()
    {
        var configured = NewPaths();
        var discovered = NewPaths();
        foreach (var paths in new[] { configured, discovered })
        {
            Directory.CreateDirectory(paths.Root);
            File.WriteAllText(Path.Combine(paths.Root, "VideoService.slnx"), "<Solution />");
        }

        Assert.Equal(configured.Root, ServiceRootResolver.ResolveServiceRoot(configured.Root, discovered.Root));
    }

    [Fact]
    public void InvalidExplicitRootFailsInsteadOfFallingBack()
    {
        var invalidRoot = NewPaths();
        var application = NewPaths();
        Directory.CreateDirectory(application.Root);
        File.WriteAllText(Path.Combine(application.Root, "VideoService.slnx"), "<Solution />");

        Assert.Throws<InvalidOperationException>(() =>
            ServiceRootResolver.ResolveServiceRoot(invalidRoot.Root, application.Root));
    }

    private static ServicePaths NewPaths()
    {
        var root = Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")
            ?? throw new InvalidOperationException("Service environment required.");
        var service = new ServicePaths(root);
        var testRoot = service.ResolveRelative($"artifacts/evaluation/m0-tests/{Guid.NewGuid():N}");
        Directory.CreateDirectory(testRoot);
        return new ServicePaths(testRoot);
    }

    private static ServiceDbContext Open(ServicePaths paths, bool create = false) => new(
        new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(new SqliteConnectionStringBuilder(paths.ConnectionString) {
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite
        }.ToString()).Options);

    private static async Task<ServicePaths> Migrated()
    {
        var paths = NewPaths();
        paths.InitializeDirectories();
        await using var db = Open(paths, true);
        await db.Database.MigrateAsync();
        return paths;
    }

    private static Video NewVideo() => new() { Id = Guid.NewGuid(), Title = "Synthetic setup test" };
    private static ProcessingJob NewJob(Guid videoId) => new() {
        Id = Guid.NewGuid(), VideoId = videoId, Kind = JobKind.Transcode
    };

    [Fact]
    public async Task MigrationIsRepeatableAndHasAllFiveTables()
    {
        var paths = await Migrated();
        await using var db = Open(paths);
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.Videos.ToListAsync());
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.Empty(await db.Attempts.ToListAsync());
        Assert.Empty(await db.Uploads.ToListAsync());
        Assert.Empty(await db.Renditions.ToListAsync());
    }

    [Fact]
    public async Task SecondActiveJobIsRejectedByRealSqlite()
    {
        var paths = await Migrated();
        await using var db = Open(paths);
        var video = NewVideo();
        db.Add(video);
        db.Add(NewJob(video.Id));
        await db.SaveChangesAsync();
        db.Add(NewJob(video.Id));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(19, Assert.IsType<SqliteException>(error.InnerException).SqliteErrorCode);
    }

    [Fact]
    public async Task TerminalJobAllowsANewGeneration()
    {
        var paths = await Migrated();
        await using var db = Open(paths);
        var video = NewVideo();
        var previous = NewJob(video.Id);
        previous.Status = JobStatus.Failed;
        db.AddRange(video, previous, NewJob(video.Id));
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.Jobs.CountAsync());
    }

    [Fact]
    public async Task FailedJobInsertRollsBackQueuedStateInSameTransaction()
    {
        var paths = await Migrated();
        var video = NewVideo();
        await using (var db = Open(paths))
        {
            db.AddRange(video, NewJob(video.Id));
            await db.SaveChangesAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            video.State = VideoState.Queued;
            await db.SaveChangesAsync();
            db.Add(NewJob(video.Id));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await transaction.RollbackAsync();
        }
        await using var verify = Open(paths);
        Assert.Equal(VideoState.Created, (await verify.Videos.SingleAsync()).State);
        Assert.Equal(1, await verify.Jobs.CountAsync());
    }

    [Fact]
    public async Task ForeignKeysAndReadyPointerAreEnforced()
    {
        var paths = await Migrated();
        await using (var db = Open(paths))
        {
            db.Add(NewJob(Guid.NewGuid()));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = Open(paths))
        {
            var video = NewVideo();
            video.State = VideoState.Ready;
            db.Add(video);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task RevisionRejectsStaleUpdateWhenWriterIncrementsIt()
    {
        var paths = await Migrated();
        await using var first = Open(paths);
        first.Add(NewVideo());
        await first.SaveChangesAsync();
        await using var second = Open(paths);
        var stale = await second.Videos.SingleAsync();
        var current = await first.Videos.SingleAsync();
        current.Revision++;
        current.Title = "Current";
        await first.SaveChangesAsync();
        stale.Title = "Stale";
        stale.Revision++;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task DueTimeOrderingRunsOnSqlite()
    {
        var paths = await Migrated();
        await using var db = Open(paths);
        foreach (var time in new long[] { 3000, 1000, 2000 })
        {
            var video = NewVideo();
            var job = NewJob(video.Id);
            job.AvailableAtUnixMs = time;
            db.AddRange(video, job);
        }
        await db.SaveChangesAsync();
        Assert.Equal(new long[] { 1000, 2000 }, await db.Jobs.Where(x => x.AvailableAtUnixMs <= 2000)
            .OrderBy(x => x.AvailableAtUnixMs).Select(x => x.AvailableAtUnixMs).ToArrayAsync());
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("data/../../outside")]
    [InlineData("data\\..\\outside")]
    [InlineData("/outside")]
    [InlineData("C:\\outside")]
    [InlineData("data/file:stream")]
    [InlineData("data/../")]
    public void RejectsUnownedOrAmbiguousPaths(string relative)
        => Assert.Throws<InvalidOperationException>(() => NewPaths().ResolveRelative(relative));

    [Fact]
    public void WritableMediaProbeLeavesNoFile()
    {
        var paths = NewPaths();
        paths.InitializeDirectories();
        paths.CheckMediaWritable();
        Assert.Empty(Directory.EnumerateFiles(paths.MediaRoot));
    }

    [Fact]
    public async Task ReadOnlyStartupDoesNotCreateMissingDatabase()
    {
        var paths = NewPaths();
        paths.InitializeDirectories();
        await using var db = Open(paths);
        Assert.False(await db.Database.CanConnectAsync());
        Assert.False(File.Exists(paths.DatabasePath));
    }
}
