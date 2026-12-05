using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VideoService.Core;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Persistence.Recovery;
using VideoService.Infrastructure.Persistence.Stores;
using VideoService.Infrastructure.Storage;
using Xunit;

namespace VideoService.IntegrationTests;

public sealed class M3PublicationTests
{
    [Fact]
    public async Task FailedPublicationRollsBackPointerAndRetainsUnpublishedFilesForRecovery()
    {
        var original = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        var paths = new ServicePaths(original.ResolveRelative($"artifacts/evaluation/m3/publication-{Guid.NewGuid():N}"));
        await DatabaseSetup.ApplyDatabaseMigrationsAsync(paths);
        await using var db = new ServiceDbContext(new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options);
        var ops = new TestVideoOperations(db, paths);
        var video = await ops.CreateVideoAsync("publication crash", default);
        await ops.UploadVideoContentAsync(video.Id, new MemoryStream([1, 2, 3]), 3, default);
        var store = new JobStore(db);
        var claim = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
        var output = paths.ResolveRelative(claim.OutputPrefix);
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "master.m3u8"), "#EXTM3U\n");
        // نفشل SQLite INSERT داخل publication transaction بعد نقل الملفات لمحاكاة فشل DB عند الإنهاء.
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER RejectPublication BEFORE INSERT ON VideoRenditions BEGIN SELECT RAISE(ABORT, 'Synthetic publication failure'); END;");
        await Assert.ThrowsAsync<DbUpdateException>(() => store.CommitValidatedHlsPublicationAsync(claim, new(2, 640, 360, false),
            [new(new("r360", 640, 360, 800000), claim.OutputPrefix + "/r360/index.m3u8", 100)], "{}", default));
        db.ChangeTracker.Clear();
        Assert.Null((await db.Videos.SingleAsync()).PublishedAttemptId);
        Assert.Equal(JobStatus.Running, (await db.Jobs.SingleAsync()).Status);
        Assert.Empty(await db.Renditions.ToListAsync());
        Assert.True(File.Exists(Path.Combine(output, "master.m3u8")));
        var playback = new VideoService.Application.Playback.GetPublishedMedia(new VideoStore(db),
            new VideoService.Infrastructure.Persistence.Queries.PublishedMediaReader(db), new LocalMediaAssetStorage(paths));
        var blocked = await Assert.ThrowsAsync<VideoService.Application.Errors.VideoOperationException>(() => playback.ExecuteAsync(video.Id, "master.m3u8", default));
        Assert.Equal("video_not_ready", blocked.Code);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, 0L));
        await new JobRecovery(db).RunAsync(default);
        await db.Attempts.ExecuteUpdateAsync(s => s.SetProperty(x => x.CompletedAtUnixMs, 1L));
        var cleanup = new OwnedMediaCleanup(paths);
        await new RecoveryMaintenance(new JobRecovery(db), new UploadRecovery(db, cleanup),
            new CleanupJobs(db, cleanup, NullLogger<CleanupJobs>.Instance), db, cleanup,
            NullLogger<RecoveryMaintenance>.Instance).RunAsync(default);
        Assert.False(Directory.Exists(output));
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.Attempts.SingleAsync()).CleanedAtUnixMs);
        Assert.Equal(VideoState.Queued, (await db.Videos.SingleAsync()).State);
    }
}
