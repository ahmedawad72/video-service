namespace VideoService.Api.Contracts;

/// <summary>
/// Exposes a stable processing error code and a short client-safe explanation.
/// </summary>
/// <remarks>
/// Retryable classifies the failure. It does not mean that automatic retries or a manual retry endpoint
/// are implemented in M1.
/// </remarks>
/// <param name="Code">A stable machine-readable failure identifier.</param>
/// <param name="Message">A client-safe explanation without internal diagnostics.</param>
/// <param name="Retryable">Whether the failure is classified as potentially retryable; no retry operation is triggered.</param>
public sealed record ProcessingErrorResponse(string Code, string Message, bool Retryable);
