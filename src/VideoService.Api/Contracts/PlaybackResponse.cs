using System.Text.Json.Serialization;

namespace VideoService.Api.Contracts;
public sealed record PlaybackResponse(Guid VideoId, string Protocol, string Url, IReadOnlyList<RenditionResponse> Renditions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ExpiresAtUtc = null);
