using Microsoft.AspNetCore.Mvc;
using VideoService.Api.Security;
using VideoService.Application.Abstractions;
using VideoService.Application.Operations;

namespace VideoService.Api.Controllers;

[ApiController]
[ServiceFilter(typeof(ManagementAccessFilter))]
[Route("api/v1/operations")]
public sealed class ServiceOperationsController(IServiceOperationsReader operations) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ServiceOperations>> GetAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await operations.ReadAsync(cancellationToken));
    }
}
