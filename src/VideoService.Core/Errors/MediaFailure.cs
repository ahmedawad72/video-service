namespace VideoService.Core;

/// <summary>
/// Signals a media validation or tool-execution failure using a stable code.
/// </summary>
/// <remarks>
/// The worker records this code in attempt and job state. Bounded local diagnostics may be attached
/// separately; they are not included in the public status response.
/// </remarks>
public sealed class MediaFailure(string code) : Exception(code)
{
    public string Code { get; } = code;
}

