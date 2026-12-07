namespace VideoService.Api.Contracts;

public sealed record ProcessingErrorResponse(string Code, string Message, bool Retryable);
