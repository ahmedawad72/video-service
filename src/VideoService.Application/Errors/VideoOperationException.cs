namespace VideoService.Application.Errors;

public sealed class VideoOperationException(string code, FailureKind kind) : Exception(code)
{
    public string Code { get; } = code;
    public FailureKind Kind { get; } = kind;
}
