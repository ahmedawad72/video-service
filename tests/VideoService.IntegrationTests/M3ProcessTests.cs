using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VideoService.Core;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Storage;
using Xunit;

namespace VideoService.IntegrationTests;

public sealed class M3ProcessTests
{
    [Fact]
    public async Task SeparateHostsRecoverKilledTranscoderAndDeletePublishedVideo()
    {
        var original = new ServicePaths(Environment.GetEnvironmentVariable("VIDEO_SERVICE_ROOT")!);
        var paths = new ServicePaths(original.ResolveRelative($"artifacts/evaluation/m3/process-{Guid.NewGuid():N}"));
        await DatabaseSetup.ApplyDatabaseMigrationsAsync(paths);
        await File.WriteAllTextAsync(Path.Combine(paths.Root, "VideoService.slnx"), "<Solution />");
        foreach (var tool in new[] { "ffmpeg", "ffprobe" })
        {
            var key = $"tools/ffmpeg/ffmpeg-9.1-essentials_build/bin/{tool}.exe";
            Directory.CreateDirectory(Path.GetDirectoryName(paths.ResolveRelative(key))!);
            File.Copy(original.ResolveRelative(key), paths.ResolveRelative(key));
        }
        // لا ننهي أي host سابق؛ نرفض الاختبار إذا كان المنفذ مستخدماً.
        var reservation = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 5187);
        try { reservation.Start(); } finally { reservation.Stop(); }
        var hosts = new List<(Process Process, Task<string> Out, Task<string> Err)>();
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5187"), Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            var api = Start("Api");
            await WaitReady();
            var id = await Create("M3 recovery", "m3-process-key");
            Assert.Equal(id, await Create("M3 recovery", "m3-process-key"));
            using (var conflict = await CreateRequest("different", "m3-process-key")) Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            using (var input = File.OpenRead(original.ResolveRelative("tests/fixtures/generated/landscape-1080p-aac-12s.mp4")))
            using (var upload = await http.PutAsync($"/api/v1/videos/{id}/content", new StreamContent(input)))
                Assert.Equal(HttpStatusCode.Accepted, upload.StatusCode);
            Assert.Equal("Queued", (await Status(id)).GetProperty("state").GetString());
            Stop(api);
            Start("Api");
            await WaitReady();
            Assert.Equal("Queued", (await Status(id)).GetProperty("state").GetString());
            using (var busy = await http.DeleteAsync($"/api/v1/videos/{id}")) Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
            var worker = Start("Worker");
            await Wait(async () => (await Status(id)).GetProperty("stage").GetString() == "Transcoding", 30);
            await Task.Delay(300);
            // نقتل Worker وحده؛ Job Object يجب أن ينهي FFmpeg دون أن يقتله الـtest نيابةً عنه.
            worker.Kill(entireProcessTree: false);
            worker.WaitForExit();
            var killedLog = await hosts.Single(x => x.Process == worker).Out;
            var processIds = killedLog.Split('\n').Where(x => x.StartsWith('{')).Select(line => JsonDocument.Parse(line))
                .Where(doc => doc.RootElement.TryGetProperty("State", out var state) && state.TryGetProperty("ProcessId", out _))
                .Select(doc => doc.RootElement.GetProperty("State").GetProperty("ProcessId").GetInt32()).ToArray();
            Assert.True(processIds.Length >= 4, "Expected tool preflight, probe, and actual FFmpeg encoding before termination");
            foreach (var childId in processIds)
            {
                bool exited;
                try { using var child = Process.GetProcessById(childId); exited = child.WaitForExit(5000); }
                catch (ArgumentException) { exited = true; }
                Assert.True(exited, $"Owned media process {childId} survived Worker termination");
            }
            await using (var db = Open())
            {
                Assert.Equal(VideoState.Processing, (await db.Videos.SingleAsync()).State);
                Assert.Equal(JobStatus.Running, (await db.Jobs.SingleAsync()).Status);
                Assert.Null((await db.Videos.SingleAsync()).PublishedAttemptId);
            }
            using (var hidden = await http.GetAsync($"/media/{id}/master.m3u8")) Assert.Equal(HttpStatusCode.Conflict, hidden.StatusCode);
            // ننتظر انتهاء الـ60s lease فعلياً، دون تعديل الساعة أوالسجلات لمحاكاة انتهاء المهلة.
            Start("Worker");
            await Wait(async () => (await Status(id)).GetProperty("state").GetString() == "Ready", 100);
            await using (var db = Open())
            {
                var attempts = await db.Attempts.OrderBy(x => x.AttemptNumber).ToListAsync();
                Assert.Equal(2, attempts.Count);
                Assert.Equal("worker_interrupted", attempts[0].ErrorCode);
                Assert.Equal(attempts[1].Id, (await db.Videos.SingleAsync()).PublishedAttemptId);
            }
            using (var master = await http.GetAsync($"/media/{id}/master.m3u8")) Assert.Equal(HttpStatusCode.OK, master.StatusCode);
            using (var delete = await http.DeleteAsync($"/api/v1/videos/{id}")) Assert.Equal(HttpStatusCode.Accepted, delete.StatusCode);
            await Wait(async () => (await Status(id)).GetProperty("state").GetString() == "Deleted", 20);
            using (var delete = await http.DeleteAsync($"/api/v1/videos/{id}")) Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
            using (var gone = await http.GetAsync($"/media/{id}/master.m3u8")) Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
            Assert.False(Directory.Exists(paths.ResolveRelative($"data/media/outputs/{id}")));
            var invalid = await Create("invalid input", null);
            using (var upload = await http.PutAsync($"/api/v1/videos/{invalid}/content", new ByteArrayContent([1, 2, 3]))) upload.EnsureSuccessStatusCode();
            await Wait(async () => (await Status(invalid)).GetProperty("state").GetString() == "Failed", 20);
            using (var retry = await http.PostAsync($"/api/v1/videos/{invalid}/retry", null)) Assert.Equal(HttpStatusCode.UnprocessableEntity, retry.StatusCode);
            await File.WriteAllTextAsync(paths.ResolveRelative("summary.json"), JsonSerializer.Serialize(new
            { passed = true, apiRestartPreservedQueue = true, killedWorkerDuringTranscoding = true, realLeaseExpiry = true,
                secondAttemptPublished = true, deleteCompleted = true, permanentRetryRejected = true, idempotencyPassed = true }));
        }
        finally
        {
            foreach (var (process, stdout, stderr) in hosts)
            {
                Stop(process);
                await File.WriteAllTextAsync(paths.ResolveRelative($"host-{process.Id}.jsonl"), await stdout);
                await File.WriteAllTextAsync(paths.ResolveRelative($"host-{process.Id}.stderr"), await stderr);
                process.Dispose();
            }
        }

        ServiceDbContext Open() => new(new DbContextOptionsBuilder<ServiceDbContext>().UseSqlite(paths.ConnectionString).Options);
        Process Start(string role)
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = paths.Root,
                RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(original.ResolveRelative($"src/VideoService.{role}/bin/Release/net10.0/VideoService.{role}.dll"));
            start.Environment["VIDEO_SERVICE_ROOT"] = paths.Root;
            start.Environment["VIDEO_SERVICE_WORKER_MODE"] = "external";
            var process = Process.Start(start)!;
            hosts.Add((process, process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync()));
            return process;
        }
        static void Stop(Process process) { if (!process.HasExited) process.Kill(entireProcessTree: true); process.WaitForExit(); }
        async Task Wait(Func<Task<bool>> condition, int seconds)
        {
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            do { if (await condition()) return; await Task.Delay(50); } while (DateTime.UtcNow < deadline);
            throw new TimeoutException("M3 process acceptance timed out; inspect retained host logs");
        }
        async Task WaitReady() => await Wait(async () =>
        {
            try { using var response = await http.GetAsync("/health/ready"); return response.IsSuccessStatusCode; }
            catch (HttpRequestException) { return false; }
        }, 20);
        async Task<JsonElement> Status(Guid id)
        {
            using var response = await http.GetAsync($"/api/v1/videos/{id}");
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.Clone();
        }
        Task<HttpResponseMessage> CreateRequest(string title, string? key)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/videos") { Content = JsonContent.Create(new { title }) };
            if (key is not null) request.Headers.Add("Idempotency-Key", key);
            return http.SendAsync(request);
        }
        async Task<Guid> Create(string title, string? key)
        {
            using var response = await CreateRequest(title, key);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("videoId").GetGuid();
        }
    }
}
