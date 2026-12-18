using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[ApiController]
[Route("api/v1/admin/metrics")]
[Authorize(Roles = AuthService.AdminRole)]
public sealed class AdminMetricsController(IAdminMetrics metrics) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AdminMetricsResponse>> GetMetrics(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await metrics.GetAsync(cancellationToken));
    }
}
