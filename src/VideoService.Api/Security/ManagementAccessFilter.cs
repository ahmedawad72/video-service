using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace VideoService.Api.Security;

public sealed class ManagementAccessFilter(IntegrationAccess access) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!access.Enabled) return;

        var response = context.HttpContext.Response;
        response.Headers.CacheControl = "private, no-store";
        var authorization = context.HttpContext.Request.Headers.Authorization;
        if (authorization.Count == 1 && access.HasManagementAccess(authorization.ToString())) return;

        response.Headers.WWWAuthenticate = "Bearer";
        context.Result = new ObjectResult(new ProblemDetails
        {
            Status = 401, Title = "unauthorized",
            Extensions = { ["code"] = "unauthorized", ["traceId"] = context.HttpContext.TraceIdentifier }
        })
        {
            StatusCode = 401,
            ContentTypes = { "application/problem+json" }
        };
    }
}
