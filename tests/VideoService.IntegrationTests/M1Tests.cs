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

public sealed class M1Tests
{
    [Fact]
    public async Task CleanupFailureDoesNotPreventAbandonOrMaskOriginalError()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var operations = new TestVideoOperations(db, paths);
        var video = await operations.CreateVideoAsync("Cleanup failure", default);
        var storage = new FailingCleanupStorage(new LocalUploadSourceStorage(paths));
        var upload = new VideoService.Application.Uploads.UploadVideo(new VideoStore(db), new UploadStore(db), storage,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<VideoService.Application.Uploads.UploadVideo>.Instance);
        var error = await Assert.ThrowsAsync<IOException>(() => upload.ExecuteAsync(video.Id, new BrokenStream(), null, default));
        Assert.Equal("Synthetic disconnect", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Created, (await db.Videos.SingleAsync()).State);
        Assert.Equal(UploadState.Abandoned, (await db.Uploads.SingleAsync()).State);
        Assert.Empty(await db.Jobs.ToListAsync());
    }

    private sealed class FailingCleanupStorage(LocalUploadSourceStorage inner) : VideoService.Application.Abstractions.IUploadSourceStorage
    {
        public UploadAttempt CreateAttempt(Guid id) => inner.CreateAttempt(id);
        public Task<VideoService.Application.Uploads.ReceivedUploadSource> ReceiveAsync(Stream input, long? length, UploadAttempt attempt, CancellationToken token)
            => inner.ReceiveAsync(input, length, attempt, token);
        public void Promote(UploadAttempt attempt) => inner.Promote(attempt);
        public void RemovePartial(UploadAttempt attempt) => throw new IOException("Synthetic cleanup failure");
    }

    private static async Task<(ServicePaths Paths, ServiceDbContext Db)> SetupAsync()
    {
        var root = Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!;
        var path = new ServicePaths(root).ResolveRelative($"artifacts/evaluation/m1-tests/{Guid.NewGuid():N}");
        var paths = new ServicePaths(path);
        paths.InitializeDirectories();
        var db = new ServiceDbContext(new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(
            new SqliteConnectionStringBuilder(paths.ConnectionString) { Mode = SqliteOpenMode.ReadWriteCreate }.ToString()).Options);
        await db.Database.MigrateAsync();
        return (paths, db);
    }

    private static async Task<Guid> QueueAsync(ServicePaths paths, ServiceDbContext db)
    {
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Synthetic test", default);
        await catalog.UploadVideoContentAsync(video.Id, new MemoryStream([1, 2, 3]), 3, default);
        return video.Id;
    }

    [Fact]
    public async Task CreateHasNoSourceOrJob()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var video = await new TestVideoOperations(db, paths).CreateVideoAsync("  Test  ", default);
        Assert.Equal("Test", video.Title);
        Assert.Equal(VideoState.Created, video.State);
        Assert.Null(video.SourceStorageKey);
        Assert.Empty(await db.Jobs.ToListAsync());
    }

    [Fact]
    public async Task UploadCommitsSourceHashAndOneJobAndRejectsOverwrite()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var id = await QueueAsync(paths, db);
        db.ChangeTracker.Clear();
        var video = await db.Videos.SingleAsync();
        Assert.Equal(VideoState.Queued, video.State);
        Assert.Equal(3, video.SourceByteCount);
        Assert.Equal("039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81", video.SourceSha256);
        Assert.True(File.Exists(paths.ResolveRelative(video.SourceStorageKey!)));
        var error = await Assert.ThrowsAsync<VideoOperationException>(() => new TestVideoOperations(db, paths).UploadVideoContentAsync(id, new MemoryStream([4]), 1, default));
        Assert.Equal("content_already_received", error.Code);
        Assert.Equal(1, await db.Jobs.CountAsync());
    }

    [Fact]
    public async Task InterruptedUploadHasNoJobAndCanBeRetried()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Disconnect", default);
        await Assert.ThrowsAsync<IOException>(() => catalog.UploadVideoContentAsync(video.Id, new BrokenStream(), null, default));
        db.ChangeTracker.Clear();
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.Equal(VideoState.Created, (await db.Videos.SingleAsync()).State);
        Assert.Empty(Directory.EnumerateFiles(paths.MediaRoot, "*.part", SearchOption.AllDirectories));
        await catalog.UploadVideoContentAsync(video.Id, new MemoryStream([1]), 1, default);
        Assert.Equal(1, await db.Jobs.CountAsync());
    }

    [Theory]
    [InlineData(0, "empty_upload")]
    [InlineData(536870913, "upload_too_large")]
    public async Task InvalidDeclaredSizeCreatesNoAttempt(long length, string code)
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Size", default);
        var failure = await Assert.ThrowsAsync<VideoOperationException>(() => catalog.UploadVideoContentAsync(video.Id, Stream.Null, length, default));
        Assert.Equal(code, failure.Code);
        Assert.Empty(await db.Uploads.ToListAsync());
        Assert.Empty(await db.Jobs.ToListAsync());
    }

    [Fact]
    public async Task ConfiguredUploadLimitIsEnforcedWithoutContentLength()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var limits = MediaWorkLimits.Default with { MaxUploadBytes = 3 };
        var catalog = new TestVideoOperations(db, paths, limits);
        var video = await catalog.CreateVideoAsync("Configured stream limit", default);
        using var oversized = new MemoryStream([1, 2, 3, 4]);
        var failure = await Assert.ThrowsAsync<VideoOperationException>(() =>
            catalog.UploadVideoContentAsync(video.Id, oversized, null, default));
        Assert.Equal("upload_too_large", failure.Code);
        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Created, (await db.Videos.SingleAsync()).State);
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.Empty(Directory.EnumerateFiles(paths.MediaRoot, "*.part", SearchOption.AllDirectories));
        using var atLimit = new MemoryStream([1, 2, 3]);
        await catalog.UploadVideoContentAsync(video.Id, atLimit, null, default);
        Assert.Single(await db.Jobs.ToListAsync());
    }

    [Fact]
    public async Task ClaimIsDurableAndSecondClaimDoesNotOwnSameJob()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        await QueueAsync(paths, db);
        var store = new JobStore(db);
        var job = await store.ClaimNextPendingTranscodeJobAsync(default);
        Assert.NotNull(job);
        Assert.Null(await store.ClaimNextPendingTranscodeJobAsync(default));
        db.ChangeTracker.Clear();
        Assert.Equal(JobStatus.Running, (await db.Jobs.SingleAsync()).Status);
        Assert.Equal(VideoState.Processing, (await db.Videos.SingleAsync()).State);
        Assert.Equal(1, await db.Attempts.CountAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostOrExpiredOwnershipCannotPublish(bool expired)
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        await QueueAsync(paths, db);
        var store = new JobStore(db);
        var job = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
        if (expired) await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtUnixMs, 0L));
        else job = job with { Token = Guid.NewGuid() };
        var published = await store.CommitValidatedHlsPublicationAsync(job, new(2, 640, 360, false), [], "{}", default);
        Assert.False(published);
        var stageError = await Assert.ThrowsAsync<MediaFailure>(() => store.UpdateProcessingStageAsync(job, ProcessingStage.Publishing, default));
        Assert.Equal("job_ownership_lost", stageError.Code);
        db.ChangeTracker.Clear();
        Assert.Null((await db.Videos.SingleAsync()).PublishedAttemptId);
        Assert.Equal(JobStatus.Running, (await db.Jobs.SingleAsync()).Status);
    }

    [Fact]
    public async Task ChangedVideoStateRollsBackJobCompletion()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        await QueueAsync(paths, db);
        var store = new JobStore(db);
        var job = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
        await db.Videos.ExecuteUpdateAsync(s => s.SetProperty(x => x.State, VideoState.Deleting));
        Assert.False(await store.CommitValidatedHlsPublicationAsync(job, new(2, 640, 360, false), [], "{}", default));
        db.ChangeTracker.Clear();
        Assert.Equal(JobStatus.Running, (await db.Jobs.SingleAsync()).Status);
        Assert.Null((await db.Videos.SingleAsync()).PublishedAttemptId);
    }

    [Theory]
    [InlineData(1920,1080,3)]
    [InlineData(640,360,1)]
    [InlineData(320,180,1)]
    [InlineData(1080,1920,3)]
    public void LadderDoesNotUpscale(int width, int height, int expected)
    {
        var ladder = MediaPolicy.SelectRenditionsForSource(new(2, width, height, false));
        Assert.Equal(expected, ladder.Count);
        Assert.All(ladder, x => { Assert.True(x.Width <= width && x.Height <= height); Assert.Equal(0, x.Width % 2); Assert.Equal(0, x.Height % 2); });
    }

    [Fact]
    public async Task UploadWithoutDeclaredLengthPersistsAllChunksAndLeavesInputOpen()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Multiple buffers", default);
        var bytes = new byte[150_000];
        new Random(42).NextBytes(bytes);
        using var input = new MemoryStream(bytes);

        await catalog.UploadVideoContentAsync(video.Id, input, null, default);

        db.ChangeTracker.Clear();
        var saved = await db.Videos.SingleAsync();
        var attempt = await db.Uploads.SingleAsync();
        Assert.Equal(VideoState.Queued, saved.State);
        Assert.Equal(2, saved.Revision);
        Assert.Equal(bytes.LongLength, saved.SourceByteCount);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), saved.SourceSha256);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(paths.ResolveRelative(saved.SourceStorageKey!)));
        Assert.Equal(UploadState.Finalized, attempt.State);
        Assert.Equal(bytes.LongLength, attempt.BytesReceived);
        Assert.Equal(attempt.FinalSourceKey, saved.SourceStorageKey);
        Assert.False(File.Exists(paths.ResolveRelative(attempt.TemporaryKey)));
        Assert.Single(await db.Jobs.ToListAsync());
        Assert.True(input.CanRead);
    }

    [Theory]
    [InlineData(0, null, "empty_upload")]
    [InlineData(3, 4L, "incomplete_upload")]
    [InlineData(3, 2L, "incomplete_upload")]
    public async Task RejectedActualSizeAbandonsAttemptAndRemovesPartialFile(int actualLength, long? declaredLength, string code)
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Actual size", default);
        using var input = new MemoryStream(new byte[actualLength]);

        var failure = await Assert.ThrowsAsync<VideoOperationException>(() =>
            catalog.UploadVideoContentAsync(video.Id, input, declaredLength, default));

        Assert.Equal(code, failure.Code);
        db.ChangeTracker.Clear();
        var saved = await db.Videos.SingleAsync();
        var attempt = await db.Uploads.SingleAsync();
        Assert.Equal(VideoState.Created, saved.State);
        Assert.Equal(2, saved.Revision);
        Assert.Null(saved.SourceStorageKey);
        Assert.Equal(UploadState.Abandoned, attempt.State);
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.Empty(Directory.EnumerateFiles(paths.MediaRoot, "*", SearchOption.AllDirectories));
        Assert.True(input.CanRead);
    }

    [Fact]
    public async Task ReservationIsCommittedBeforeStreamingAndRejectsConcurrentUpload()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Competing upload", default);
        using var input = new ObservedReadStream([1, 2, 3], async () =>
        {
            await using var observer = OpenUploadObserver(paths);
            var reserved = await observer.Videos.SingleAsync();
            Assert.Equal(VideoState.Uploading, reserved.State);
            Assert.Equal(1, reserved.Revision);
            Assert.Equal(UploadState.Receiving, (await observer.Uploads.SingleAsync()).State);
            Assert.Empty(await observer.Jobs.ToListAsync());

            var conflict = await Assert.ThrowsAsync<VideoOperationException>(() =>
                new TestVideoOperations(observer, paths).UploadVideoContentAsync(video.Id, Stream.Null, 1, default));
            Assert.Equal("upload_in_progress", conflict.Code);
            Assert.Single(await observer.Uploads.ToListAsync());
        });

        await catalog.UploadVideoContentAsync(video.Id, input, 3, default);

        Assert.True(input.WasObserved);
        Assert.Single(await db.Jobs.ToListAsync());
    }

    [Fact]
    public async Task CancellationDuringReceiveReleasesReservationAndAllowsRetry()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Cancelled receive", default);
        using var cancellation = new CancellationTokenSource();
        using var input = new ObservedReadStream([1, 2, 3], () =>
        {
            cancellation.Cancel();
            return Task.CompletedTask;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            catalog.UploadVideoContentAsync(video.Id, input, 3, cancellation.Token));

        db.ChangeTracker.Clear();
        Assert.Equal(VideoState.Created, (await db.Videos.SingleAsync()).State);
        Assert.Equal(UploadState.Abandoned, (await db.Uploads.SingleAsync()).State);
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.Empty(Directory.EnumerateFiles(paths.MediaRoot, "*", SearchOption.AllDirectories));
        Assert.True(input.CanRead);
        await catalog.UploadVideoContentAsync(video.Id, new MemoryStream([4]), 1, default);
        Assert.Single(await db.Jobs.ToListAsync());
    }

    [Fact]
    public async Task LostUploadRevisionCannotFinalizeOrResetNewerOwnership()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Lost upload ownership", default);
        using var input = new ObservedReadStream([1, 2, 3], async () =>
        {
            // كاتب مستقل يغيّر الملكية أثناء الاستقبال؛ لا توجد Transaction رفع مفتوحة تمنعه.
            await using var observer = OpenUploadObserver(paths);
            await observer.Videos.ExecuteUpdateAsync(s => s.SetProperty(x => x.Revision, x => x.Revision + 1));
        });

        var failure = await Assert.ThrowsAsync<VideoOperationException>(() =>
            catalog.UploadVideoContentAsync(video.Id, input, 3, default));

        Assert.Equal("upload_ownership_lost", failure.Code);
        db.ChangeTracker.Clear();
        var saved = await db.Videos.SingleAsync();
        var attempt = await db.Uploads.SingleAsync();
        Assert.Equal(VideoState.Uploading, saved.State);
        Assert.Equal(2, saved.Revision);
        Assert.Null(saved.SourceStorageKey);
        Assert.Equal(UploadState.Receiving, attempt.State);
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.False(File.Exists(paths.ResolveRelative(attempt.TemporaryKey)));
        Assert.True(File.Exists(paths.ResolveRelative(attempt.FinalSourceKey)));
    }

    [Fact]
    public async Task FailedJobInsertRollsBackSourceAndAttemptFinalization()
    {
        var (paths, db) = await SetupAsync();
        await using var owned = db;
        var catalog = new TestVideoOperations(db, paths);
        var video = await catalog.CreateVideoAsync("Failed finalization", default);
        // نُفشل INSERT داخل قاعدة الاختبار فقط للتحقق من ذرية تثبيت المصدر والمحاولة والـ Job.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectUploadJob BEFORE INSERT ON ProcessingJobs
            BEGIN SELECT RAISE(ABORT, 'Synthetic job failure'); END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            catalog.UploadVideoContentAsync(video.Id, new MemoryStream([1, 2, 3]), 3, default));

        db.ChangeTracker.Clear();
        var saved = await db.Videos.SingleAsync();
        var attempt = await db.Uploads.SingleAsync();
        Assert.Equal(VideoState.Created, saved.State);
        Assert.Equal(2, saved.Revision);
        Assert.Null(saved.SourceStorageKey);
        Assert.Null(saved.SourceByteCount);
        Assert.Null(saved.SourceSha256);
        Assert.Equal(UploadState.Abandoned, attempt.State);
        Assert.Equal(0, attempt.BytesReceived);
        Assert.Empty(await db.Jobs.ToListAsync());
        Assert.False(File.Exists(paths.ResolveRelative(attempt.TemporaryKey)));
        // المصدر المنقول يُحفظ للفحص؛ حذفه عند فشل Commit ليس جزءاً من مسار التعافي الحالي.
        Assert.True(File.Exists(paths.ResolveRelative(attempt.FinalSourceKey)));
    }

    private static ServiceDbContext OpenUploadObserver(ServicePaths paths) => new(
        new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options);

    private sealed class ObservedReadStream(byte[] bytes, Func<Task> onFirstRead) : MemoryStream(bytes)
    {
        public bool WasObserved { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!WasObserved)
            {
                WasObserved = true;
                await onFirstRead();
            }
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class BrokenStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException<int>(new IOException("Synthetic disconnect"));
    }

    [Fact]
    public async Task EncoderTimeoutStopsTheChildAndReturnsStableCode()
    {
        var paths = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        var runner = new MediaToolRunner(paths);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<MediaFailure>(() => runner.RunMediaToolAsync("ffmpeg",
            ["-hide_banner", "-v", "error", "-nostdin", "-re", "-f", "lavfi", "-i", "testsrc=size=16x16:rate=1", "-t", "30", "-f", "null", "-"],
            paths.Root, TimeSpan.FromMilliseconds(200), default));
        Assert.Equal("processing_timeout", error.Code);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task HostCancellationIsNotReportedAsEncoderSuccess()
    {
        var paths = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MediaToolRunner(paths).RunMediaToolAsync("ffmpeg",
            ["-hide_banner", "-v", "error", "-nostdin", "-re", "-f", "lavfi", "-i", "testsrc=size=16x16:rate=1", "-t", "30", "-f", "null", "-"],
            paths.Root, TimeSpan.FromSeconds(30), cancellation.Token));
    }
}
