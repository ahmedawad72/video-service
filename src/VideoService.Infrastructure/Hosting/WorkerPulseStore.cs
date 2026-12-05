using System.Text.Json;
using VideoService.Infrastructure.Storage;

namespace VideoService.Infrastructure.Hosting;

public sealed class WorkerPulseStore(ServicePaths paths)
{
    public static TimeSpan FreshnessWindow { get; } = TimeSpan.FromSeconds(20);

    internal async Task PublishAsync(string activity, CancellationToken cancellationToken)
    {
        var target = paths.ResolveRelative("data/metadata/worker-pulse.json");
        var temporary = paths.ResolveRelative($"data/metadata/.worker-pulse-{Guid.NewGuid():N}.tmp");
        try
        {
            var pulse = new WorkerPulse(DateTimeOffset.UtcNow, activity);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(pulse), cancellationToken);

            // الـAPI قد تقرأ من Process مختلفة. التبديل الذري يضمن قراءة سجل قديم أو جديد كامل.
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal async Task<WorkerPulse?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(paths.ResolveRelative("data/metadata/worker-pulse.json"),
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync<WorkerPulse>(stream, cancellationToken: cancellationToken);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (JsonException) { return null; }
    }
}
