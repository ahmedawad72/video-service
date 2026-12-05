using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VideoService.Application.Errors;
using VideoService.Application.Processing;
using VideoService.Application.Videos;
using VideoService.Core;
using VideoService.Infrastructure.Media;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Persistence.Queries;
using VideoService.Infrastructure.Persistence.Stores;
using VideoService.Infrastructure.Storage;
using Xunit;

namespace VideoService.IntegrationTests;

public sealed class M2Tests
{
    [Theory]
    [InlineData("portrait", 360, 640, false, 30, "libx264", null)]
    [InlineData("silent", 640, 360, false, 30, "libx264", null)]
    [InlineData("small", 320, 180, true, 30, "libx264", null)]
    [InlineData("fps60", 640, 360, true, 60, "libx264", null)]
    [InlineData("odd", 321, 181, false, 30, "libx264", null)]
    [InlineData("codec", 640, 360, false, 30, "mpeg4", "unsupported_media")]
    [InlineData("sar", 640, 360, false, 30, "libx264", "unsupported_media")]
    [InlineData("hdr", 640, 360, false, 30, "libx264", "unsupported_media")]
    [InlineData("rotation90", 640, 360, true, 30, "libx264", null)]
    [InlineData("rotation180", 640, 360, true, 30, "libx264", null)]
    [InlineData("rotation270", 640, 360, true, 30, "libx264", null)]
    public async Task RealMediaMatrix(string name, int width, int height, bool audio, int fps, string codec, string? expectedError)
    {
        var original = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        var paths = new ServicePaths(original.ResolveRelative($"artifacts/evaluation/m2/{name}-{Guid.NewGuid():N}"));
        await DatabaseSetup.ApplyDatabaseMigrationsAsync(paths);
        var runner = new MediaToolRunner(original);
        var fixture = paths.ResolveRelative("fixture.mp4");
        var args = new List<string> { "-hide_banner", "-v", "error", "-nostdin", "-n", "-f", "lavfi", "-i",
            $"testsrc=size={width}x{height}:rate={fps}" };
        if (audio) args.AddRange(["-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000"]);
        args.AddRange(["-t", "5", "-c:v", codec, "-threads", "2"]);
        if (codec == "libx264") args.AddRange(["-preset", "ultrafast"]);
        args.AddRange(["-pix_fmt", name == "odd" ? "yuv444p" : "yuv420p"]);
        if (name == "sar") args.AddRange(["-vf", "setsar=2/1"]);
        if (name == "hdr") args.AddRange(["-x264-params", "colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc"]);
        if (audio) args.AddRange(["-c:a", "aac"]);
        args.Add(fixture);
        await runner.RunMediaToolAsync("ffmpeg", args, paths.Root, TimeSpan.FromSeconds(60), default);
        if (name.StartsWith("rotation", StringComparison.Ordinal))
        {
            var rotated = paths.ResolveRelative("rotated.mp4");
            await runner.RunMediaToolAsync("ffmpeg", ["-v", "error", "-nostdin", "-n", "-display_rotation:v:0", name[8..],
                "-i", fixture, "-c", "copy", rotated], paths.Root, TimeSpan.FromSeconds(20), default);
            fixture = rotated;
        }
        await File.WriteAllTextAsync(paths.ResolveRelative("fixture-manifest.json"), JsonSerializer.Serialize(new
        {
            name, generatorArguments = args, rotationDegrees = name.StartsWith("rotation") ? name[8..] : "0",
            sha256 = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(fixture))),
            provenance = "Project-generated FFmpeg testsrc and sine", license = "Project-generated synthetic media"
        }));
        await using var db = new ServiceDbContext(new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options);
        var operations = new TestVideoOperations(db, paths);
        var video = await operations.CreateVideoAsync(name, default);
        await using (var input = File.OpenRead(fixture)) await operations.UploadVideoContentAsync(video.Id, input, input.Length, default);
        var store = new JobStore(db);
        var job = (await store.ClaimNextPendingTranscodeJobAsync(default))!;
        await new ProcessVideoJob(store, new SourceProbe(paths, runner), new HlsEncoder(paths, runner),
            new HlsOutputValidator(paths, runner), new LocalProcessingStorage(paths), NullLogger<ProcessVideoJob>.Instance).ExecuteAsync(job, default);
        db.ChangeTracker.Clear();
        var saved = await db.Videos.SingleAsync();
        var attempt = await db.Attempts.SingleAsync();
        Assert.Equal(expectedError is null ? VideoState.Ready : VideoState.Failed, saved.State);
        Assert.Equal(expectedError, attempt.ErrorCode);
        if (expectedError is null)
        {
            var source = JsonSerializer.Deserialize<SourceInfo>(saved.SourceInfoJson!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(name is "rotation90" or "rotation270" ? height : width, source.Width);
            Assert.Equal(name is "rotation90" or "rotation270" ? width : height, source.Height);
            Assert.Equal(audio, source.HasAudio);
            var renditions = await db.Renditions.ToListAsync();
            Assert.NotEmpty(renditions);
            Assert.All(renditions, x => { Assert.True(x.Width <= source.Width && x.Height <= source.Height); Assert.Equal(0, x.Width % 2); Assert.Equal(0, x.Height % 2); });
            // HLS validator فك كل rendition بالفعل؛ نفحص FPS الفعلي أيضاً.
            var probe = await runner.RunMediaToolAsync("ffprobe", ["-v", "error", "-protocol_whitelist", "file", "-select_streams", "v:0",
                "-show_entries", "stream=r_frame_rate", "-of", "json", paths.ResolveRelative(renditions[0].PlaylistKey)], paths.Root, TimeSpan.FromSeconds(15), default);
            Assert.Contains("30/1", probe.StandardOutput);
        }
        await File.WriteAllTextAsync(paths.ResolveRelative("result.json"), JsonSerializer.Serialize(new { name, state = saved.State.ToString(), attempt.ErrorCode }));
    }

    [Theory]
    [InlineData(321, 181)]
    [InlineData(1921, 1081)]
    public void OddDimensionsRoundDownWithoutUpscaling(int width, int height)
    {
        Assert.All(MediaPolicy.SelectRenditionsForSource(new(5, width, height, false)), x =>
        { Assert.Equal(0, x.Width % 2); Assert.Equal(0, x.Height % 2); Assert.True(x.Width <= width && x.Height <= height); });
    }

    [Theory]
    [InlineData(10801, 640, 360)]
    [InlineData(0, 640, 360)]
    [InlineData(5, 4000, 2160)]
    public void PolicyRejectsOutOfBudgetInput(double duration, int width, int height) =>
        Assert.Throws<MediaFailure>(() => MediaPolicy.SelectRenditionsForSource(new(duration, width, height, false)));

    [Fact]
    public void PolicyAcceptsThreeHourSource() =>
        Assert.NotEmpty(MediaPolicy.SelectRenditionsForSource(new(MediaPolicy.MaxSourceDurationSeconds, 640, 360, false)));

    [Fact]
    public async Task ValidationRejectsWrongDimensionsInALaterSegment()
    {
        var original = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        var paths = new ServicePaths(original.ResolveRelative($"artifacts/evaluation/m2/invalid-segment-{Guid.NewGuid():N}"));
        Directory.CreateDirectory(paths.Root);
        var runner = new MediaToolRunner(original);
        await runner.RunMediaToolAsync("ffmpeg", ["-v", "error", "-nostdin", "-n", "-f", "lavfi", "-i",
            "testsrc2=size=1280x720:rate=30", "-t", "8", "-c:v", "libx264", "-preset", "ultrafast",
            "-pix_fmt", "yuv420p", paths.ResolveRelative("fixture.mp4")], paths.Root, TimeSpan.FromSeconds(30), default);
        var source = await new SourceProbe(paths, runner).ProbeAndValidateSourceAsync("fixture.mp4", default);
        var specs = MediaPolicy.SelectRenditionsForSource(source);
        await new HlsEncoder(paths, runner).EncodeHlsRenditionsAsync("fixture.mp4", "work", source, specs, default);

        // نفس الاسم والـContainer صالحين، لكن Segment في منتصف الـRendition أبعادها من جودة تانية.
        File.Copy(paths.ResolveRelative("work/r480/segment_00001.ts"), paths.ResolveRelative("work/r720/segment_00001.ts"), overwrite: true);
        var error = await Assert.ThrowsAsync<MediaFailure>(() => new HlsOutputValidator(paths, runner)
            .ValidateHlsOutputsAndWriteMasterPlaylistAsync("work", "outputs", source, specs, default));
        Assert.Equal("output_validation_failed", error.Code);
        Assert.False(File.Exists(paths.ResolveRelative("work/master.m3u8")));
    }

    [Fact]
    public async Task KeysetPaginationHandlesEqualTimestampsAndValidatesCursor()
    {
        var original = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        var paths = new ServicePaths(original.ResolveRelative($"artifacts/evaluation/m2/paging-{Guid.NewGuid():N}"));
        await DatabaseSetup.ApplyDatabaseMigrationsAsync(paths);
        await using var db = new ServiceDbContext(new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options);
        for (var i = 0; i < 7; i++) db.Videos.Add(new Video { Id = Guid.NewGuid(), Title = "page", CreatedAtUnixMs = 100 });
        await db.SaveChangesAsync();
        var list = new ListVideos(new VideoListReader(db));
        var ids = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await list.ExecuteAsync(null, 2, cursor, default);
            ids.AddRange(page.Items.Select(x => x.VideoId));
            cursor = page.NextCursor;
        } while (cursor is not null && ids.Count < 10);
        Assert.Equal(7, ids.Count);
        Assert.Equal(7, ids.Distinct().Count());
        Assert.Null((await list.ExecuteAsync(null, 999, null, default)).NextCursor);
        await Assert.ThrowsAsync<VideoOperationException>(() => list.ExecuteAsync(null, 0, null, default));
        await Assert.ThrowsAsync<VideoOperationException>(() => list.ExecuteAsync(null, 2, "bad", default));
        Assert.Empty((await list.ExecuteAsync("Ready", 20, null, default)).Items);
    }
}
