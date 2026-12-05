using System.Text.Json.Serialization;

namespace VideoService.Application.Processing;

internal sealed record ProcessingTimings(long ProbeMs, long TranscodeMs, long ValidationMs, long PublishPreparationMs,
    long TotalProcessingMs)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? PublishMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ReadyProcessingMs { get; init; }
}
