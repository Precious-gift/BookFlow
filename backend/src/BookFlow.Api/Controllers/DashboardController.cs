using BookFlow.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[Route("api/v1/dashboard")]
public sealed class DashboardController(IDashboardMetrics metrics, ITenantContext tenant) : OwnerControllerBase
{
    [HttpGet("metrics")]
    public async Task<IActionResult> GetMetrics(CancellationToken cancellationToken)
    {
        if (Request.Query.Keys.Any(k => string.Equals(k, "tenantId", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(k, "ownerId", StringComparison.OrdinalIgnoreCase)))
            return Problem(statusCode: 400, title: "Bad Request", detail: "Client-supplied tenant identifiers are prohibited.");
        Response.Headers.CacheControl = "no-store";
        return Ok(await metrics.GetAsync(tenant.BusinessId, cancellationToken));
    }
}
