using VideoService.Application.Abstractions;
using VideoService.Application.Processing;

using VideoService.Core;
namespace VideoService.Infrastructure.Storage;

public sealed class LocalProcessingStorage(ServicePaths paths) : IProcessingStorage
{
    public string GetWorkKey(ClaimedJob job) => $"data/media/work/{job.VideoId:D}/{job.AttemptId:D}";

    public void MoveValidatedOutputs(string workKey, string outputKey)
    {
        var work = paths.ResolveRelative(workKey);
        var output = paths.ResolveRelative(outputKey);
       
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        Directory.Move(work, output);
    }
}
