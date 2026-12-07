namespace VideoService.Core;

public sealed class MediaFailure(string code) : Exception(code)
{
    public string Code { get; } = code;
}

