using VideoService.Infrastructure.Media;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Health;
public sealed class MediaToolPreflight(ServicePaths paths, MediaToolRunner runner)
{
    private bool validated;
    public async Task<bool> CheckAsync(CancellationToken token)
    {
        if (!runner.Available) { validated = false; return false; }
        if (validated) return true;
        foreach (var tool in new[] { "ffmpeg", "ffprobe" })
            await runner.RunMediaToolAsync(tool, ["-version"], paths.Root, TimeSpan.FromSeconds(10), token);
        validated = true;
        return true;
    }
}
