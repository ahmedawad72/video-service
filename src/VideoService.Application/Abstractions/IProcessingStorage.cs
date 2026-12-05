using VideoService.Application.Processing;

namespace VideoService.Application.Abstractions;

public interface IProcessingStorage
{
    string GetWorkKey(ClaimedJob job);
    void MoveValidatedOutputs(string workKey, string outputKey);
}
