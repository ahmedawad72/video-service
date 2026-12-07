using VideoService.Application.Errors;
using VideoService.Api.Mapping;

namespace VideoService.Api.Middleware;

internal sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        // Replacing an already-started response would corrupt it. A disconnected request cannot receive
        // a useful error body, so neither case is handled by this mapping filter.
        catch (Exception ex) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        {
            var (status, code) = ex switch
            {
                VideoOperationException failure => (MapStatus(failure.Kind), failure.Code),
                BadHttpRequestException bad => (bad.StatusCode, "invalid_request"),
                IOException => (503, "storage_unavailable"),
                OperationCanceledException => (408, "upload_timeout"),
                _ => (500, "internal_error")
            };
            logger.LogWarning("Request failed: {Code}; traceId={TraceId}", code, context.TraceIdentifier);

            // Return only stable public fields. Raw exception messages may contain internal paths or diagnostics.
            context.Response.Clear();
            await Results.Problem(statusCode: status, title: PublicFailureMessages.For(code),
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["traceId"] = context.TraceIdentifier
                }).ExecuteAsync(context);
        }
    }
    private static int MapStatus(FailureKind kind) => kind switch
    {
        FailureKind.Validation => 400, FailureKind.NotFound => 404, FailureKind.Conflict => 409,
        FailureKind.Gone => 410, FailureKind.Unprocessable => 422, FailureKind.PayloadTooLarge => 413, _ => 500
    };
}
