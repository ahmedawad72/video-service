using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VideoService.Application.Errors;
using VideoService.Application.Processing;
using VideoService.Application.Videos;
using VideoService.Core;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Persistence.Stores;
using VideoService.Infrastructure.Persistence.Recovery;
using VideoService.Infrastructure.Storage;
using Xunit;

namespace VideoService.IntegrationTests;

public sealed class M3Tests : IAsyncLifetime
{
    private ServicePaths paths = null!;
    public async Task InitializeAsync()
    {
        var root = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        paths = new ServicePaths(root.ResolveRelative($"artifacts/evaluation/m3/tests/{Guid.NewGuid():N}"));
        await DatabaseSetup.ApplyDatabaseMigrationsAsync(paths);
    }
    public Task DisposeAsync() => Task.CompletedTask;
    private ServiceDbContext Open() => new(new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options);
    private async Task<Guid> QueueAsync(ServiceDbContext db)
    {
        var ops = new TestVideoOperations(db, paths);
        var video = await ops.CreateVideoAsync("M3 synthetic", default);
        await ops.UploadVideoContentAsync(video.Id, new MemoryStream([1, 2, 3]), 3, default);
        return video.Id;
    }
    private VideoLifecycleStore Lifecycle(ServiceDbContext db) => new(db, new OwnedMediaCleanup(paths));
    private CleanupJobs Cleanup(ServiceDbContext db) => new(db, new OwnedMediaCleanup(paths), NullLogger<CleanupJobs>.Instance);

    [Fact]
    public async Task OldPermanentFailureReleasesSourceAndKeepsFailureRecord()
    {
        await using var db = Open();
        var permanentId = await QueueAsync(db);
        var store = new JobStore(db);
        await store.MarkProcessingJobFailedAsync((await store.ClaimNextPendingTranscodeJobAsync(default))!,
            "unsupported_media", default);
        var source = (await db.Videos.AsNoTracking().SingleAsync()).SourceStorageKey!;
        var sourcePath = paths.ResolveRelative(source);
        await db.Videos.Where(video => video.Id == permanentId)
            .ExecuteUpdateAsync(update => update.SetProperty(video => video.UpdatedAtUnixMs, 0L));

        var retryableId = await QueueAsync(db);
        await db.Jobs.Where(job => job.VideoId == retryableId)
            .ExecuteUpdateAsync(update => update.SetProperty(job => job.MaxAttempts, 1));
        await store.MarkProcessingJobFailedAsync((await store.ClaimNextPendingTranscodeJobAsync(default))!,
            "encoder_failed", default);
        await db.Videos.Where(video => video.Id == retryableId)
            .ExecuteUpdateAsync(update => update.SetProperty(video => video.UpdatedAtUnixMs, 0L));
        var retryableSource = (await db.Videos.AsNoTracking().SingleAsync(video => video.Id == retryableId)).SourceStorageKey!;

        var storage = new OwnedMediaCleanup(paths);
        var recovery = new RecoveryMaintenance(new JobRecovery(db), new UploadRecovery(db, storage),
            Cleanup(db), db, storage, NullLogger<RecoveryMaintenance>.Instance);
        await recovery.RunAsync(default);
        await recovery.RunAsync(default);

        Assert.False(File.Exists(sourcePath));
        Assert.Null((await db.Videos.AsNoTracking().SingleAsync(video => video.Id == permanentId)).SourceStorageKey);
        Assert.Equal("unsupported_media", (await db.Jobs.AsNoTracking().SingleAsync(job => job.VideoId == permanentId)).ErrorCode);
        Assert.Equal(VideoState.Failed, (await db.Videos.AsNoTracking().SingleAsync(video => video.Id == permanentId)).State);
        Assert.True(File.Exists(paths.ResolveRelative(retryableSource)));
    }

    [Fact]
    public async Task TransientFailuresHaveBackoffAndStopAtMaxAttempts()
    {
        await using var db = Open();
        await QueueAsync(db);
        var store = new JobStore(db);
        for (var i = 1; i <= 3; i++)
        {
            var job = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
            Assert.NotNull(job);
            var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await store.MarkProcessingJobFailedAsync(job, "encoder_failed", default);
            db.ChangeTracker.Clear();
            var saved = await db.Jobs.SingleAsync();
            Assert.Equal(i, saved.AttemptCount);
            Assert.Equal(i == 3 ? JobStatus.Failed : JobStatus.Pending, saved.Status);
            Assert.Equal(i == 3 ? VideoState.Failed : VideoState.Queued, (await db.Videos.SingleAsync()).State);
            if (i < 3)
            {
                Assert.True(saved.AvailableAtUnixMs >= before + ProcessingFailurePolicy.BackoffMilliseconds(i));
                Assert.Null(await store.ClaimNextPendingTranscodeJobAsync(default));
                await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.AvailableAtUnixMs, 0L));
            }
        }
        Assert.Null(await store.ClaimNextPendingTranscodeJobAsync(default));
        Assert.Equal(3, await db.Attempts.CountAsync());
    }

    [Fact]
    public async Task ExpiryRecoversJobAndOldAttemptCannotOverwriteNewOwner()
    {
        await using var db = Open();
        await QueueAsync(db);
        var store = new JobStore(db);
        var old = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, 0L));
        await new JobRecovery(db).RunAsync(default);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.AvailableAtUnixMs, 0L));
        var current = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
        Assert.NotEqual(old.Token, current.Token);
        Assert.NotEqual(old.OutputPrefix, current.OutputPrefix);
        Assert.False(await store.CommitValidatedHlsPublicationAsync(old, new(2, 640, 360, false), [], "{}", default));
        await store.MarkProcessingJobFailedAsync(old, "invalid_media", default);
        await Assert.ThrowsAsync<MediaFailure>(() => store.UpdateProcessingStageAsync(old, ProcessingStage.Publishing, default));
        Assert.True(await store.CommitValidatedHlsPublicationAsync(current, new(2, 640, 360, false), [], "{}", default));
        db.ChangeTracker.Clear();
        Assert.Equal(current.AttemptId, (await db.Videos.SingleAsync()).PublishedAttemptId);
        Assert.False(await store.CommitValidatedHlsPublicationAsync(current, new(2, 640, 360, false), [], "{}", default));
    }

    [Fact]
    public async Task ExhaustedExpiredJobBecomesFailedInsteadOfStuckProcessing()
    {
        await using var db = Open();
        await QueueAsync(db);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.MaxAttempts, 1));
        await new JobStore(db).ClaimNextPendingTranscodeJobAsync(default);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, 0L));
        await new JobRecovery(db).RunAsync(default);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Failed, (await db.Videos.SingleAsync()).State);
        Assert.Equal(JobStatus.Failed, (await db.Jobs.SingleAsync()).Status);
    }

    [Theory]
    [InlineData("invalid_media")]
    [InlineData("unsupported_media")]
    [InlineData("output_validation_failed")]
    public async Task PermanentFailureDoesNotAutoRetryOrPermitManualRetry(string code)
    {
        await using var db = Open();
        var id = await QueueAsync(db);
        var store = new JobStore(db);
        await store.MarkProcessingJobFailedAsync((await store.ClaimNextPendingTranscodeJobAsync(default))!, code, default);
        Assert.Null(await store.ClaimNextPendingTranscodeJobAsync(default));
        var error = await Assert.ThrowsAsync<VideoOperationException>(() => Lifecycle(db).RequestRetryAsync(id, default));
        Assert.Equal("retry_not_allowed", error.Code);
    }

    [Fact]
    public async Task ConcurrentRetryCreatesOnlyOneNewJobAndMissingSourceIsConflict()
    {
        await using var db = Open();
        var id = await QueueAsync(db);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.MaxAttempts, 1));
        var store = new JobStore(db);
        await store.MarkProcessingJobFailedAsync((await store.ClaimNextPendingTranscodeJobAsync(default))!, "processing_timeout", default);
        var source = (await db.Videos.AsNoTracking().SingleAsync()).SourceStorageKey!;
        var file = paths.ResolveRelative(source);
        File.Delete(file);
        var missing = await Assert.ThrowsAsync<VideoOperationException>(() => Lifecycle(db).RequestRetryAsync(id, default));
        Assert.Equal("source_unavailable", missing.Code);
        await File.WriteAllBytesAsync(file, [1, 2, 3]);
        async Task Retry() { await using var other = Open(); await Lifecycle(other).RequestRetryAsync(id, default); }
        await Task.WhenAll(Task.Run(Retry), Task.Run(Retry));
        Assert.Equal(2, await db.Jobs.CountAsync());
        Assert.Equal(1, await db.Jobs.CountAsync(x => x.Status == JobStatus.Pending));
    }

    [Fact]
    public async Task ConcurrentClaimsDoNotCreateTwoOwners()
    {
        await using var db = Open();
        await QueueAsync(db);
        async Task<ClaimedJob?> Claim() { await using var other = Open(); return await new JobStore(other).ClaimNextPendingTranscodeJobAsync(default); }
        var claims = await Task.WhenAll(Task.Run(Claim), Task.Run(Claim));
        Assert.Single(claims, x => x is not null);
        Assert.Single(await db.Attempts.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedUploadBeforeOrAfterRenameIsAbandonedAndSafeToRetry(bool promoted)
    {
        await using var db = Open();
        var ops = new TestVideoOperations(db, paths);
        var video = await ops.CreateVideoAsync("crash upload", default);
        var storage = new LocalUploadSourceStorage(paths);
        var attempt = storage.CreateAttempt(video.Id);
        var reservation = new VideoService.Application.Uploads.UploadReservation(attempt, 1);
        await new UploadStore(db).ReserveAsync(video, reservation, default);
        await storage.ReceiveAsync(new MemoryStream([1, 2, 3]), 3, attempt, default);
        if (promoted) storage.Promote(attempt);
        await db.Uploads.ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, 0L));
        await new UploadRecovery(db, new OwnedMediaCleanup(paths)).RunAsync(default);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Created, (await db.Videos.SingleAsync()).State);
        Assert.Equal(UploadState.Abandoned, (await db.Uploads.SingleAsync()).State);
        Assert.NotNull((await db.Uploads.SingleAsync()).CleanedAtUnixMs);
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.False(File.Exists(paths.ResolveRelative(attempt.FinalSourceKey)));
        Assert.False(File.Exists(paths.ResolveRelative(attempt.TemporaryKey)));
        await ops.UploadVideoContentAsync(video.Id, new MemoryStream([4]), 1, default);
        await new UploadRecovery(db, new OwnedMediaCleanup(paths)).RunAsync(default);
        Assert.True(File.Exists(paths.ResolveRelative((await db.Videos.AsNoTracking().SingleAsync()).SourceStorageKey!)));
    }

    [Fact]
    public async Task IdempotentCreateRacesReplayAndRejectDifferentPayload()
    {
        async Task<Guid> Create() { await using var db = Open(); return (await new CreateVideo(new VideoStore(db)).ExecuteAsync("same", default, "m3-key")).Id; }
        var ids = await Task.WhenAll(Task.Run(Create), Task.Run(Create));
        Assert.Equal(ids[0], ids[1]);
        await using var db = Open();
        Assert.Single(await db.Videos.ToListAsync());
        var error = await Assert.ThrowsAsync<VideoOperationException>(() => new CreateVideo(new VideoStore(db)).ExecuteAsync("different", default, "m3-key"));
        Assert.Equal("idempotency_conflict", error.Code);
    }

    [Fact]
    public async Task DeleteIsIdempotentAndNeverDeletesAnotherVideo()
    {
        await using var db = Open();
        var id = await QueueAsync(db);
        await Assert.ThrowsAsync<VideoOperationException>(() => Lifecycle(db).RequestDeleteAsync(id, default));
        var store = new JobStore(db);
        await store.MarkProcessingJobFailedAsync((await store.ClaimNextPendingTranscodeJobAsync(default))!, "invalid_media", default);
        var other = Guid.NewGuid();
        var otherFile = paths.ResolveRelative($"data/media/outputs/{other:D}/keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(otherFile)!);
        await File.WriteAllTextAsync(otherFile, "keep");
        await Lifecycle(db).RequestDeleteAsync(id, default);
        await Lifecycle(db).RequestDeleteAsync(id, default);
        Assert.Equal(1, await db.Jobs.CountAsync(x => x.Kind == JobKind.Cleanup));
        await Cleanup(db).RunAsync(default);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Deleted, (await db.Videos.SingleAsync()).State);
        Assert.True(File.Exists(otherFile));
        Assert.False(Directory.Exists(paths.ResolveRelative($"data/media/sources/{id:D}")));
        Assert.Equal(VideoState.Deleted, (await Lifecycle(db).RequestDeleteAsync(id, default)).State);
    }

    [Fact]
    public async Task CleanupFailureRetriesWithAlreadyDeletedDirectoriesAndCanBeResumed()
    {
        await using var db = Open();
        var video = await new TestVideoOperations(db, paths).CreateVideoAsync("locked cleanup", default);
        var file = paths.ResolveRelative($"data/media/outputs/{video.Id:D}/locked.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "locked");
        await Lifecycle(db).RequestDeleteAsync(video.Id, default);
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.MaxAttempts, 1));
        using (var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) await Cleanup(db).RunAsync(default);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Deleting, (await db.Videos.SingleAsync()).State);
        Assert.Equal(JobStatus.Failed, (await db.Jobs.SingleAsync()).Status);
        await Lifecycle(db).RequestDeleteAsync(video.Id, default);
        await Cleanup(db).RunAsync(default);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Deleted, (await db.Videos.SingleAsync()).State);
    }

    [Fact]
    public async Task HeartbeatRenewsUsingSeparateScope()
    {
        await using var db = Open();
        await QueueAsync(db);
        var job = (await new JobStore(db).ClaimNextPendingTranscodeJobAsync(default))!;
        var expiry = DateTimeOffset.UtcNow.AddSeconds(20).ToUnixTimeMilliseconds();
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, expiry));
        var services = new ServiceCollection().AddDbContext<ServiceDbContext>(o => o.UseSqlite(paths.ConnectionString)).BuildServiceProvider();
        await using var owner = services;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new JobHeartbeat(services.GetRequiredService<IServiceScopeFactory>()).RunAsync(job, stop.Token));
        db.ChangeTracker.Clear();
        Assert.True((await db.Jobs.SingleAsync()).LeaseExpiresAtUnixMs > expiry + 30_000);
    }
}
