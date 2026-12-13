using BookFlow.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[Route("api/v1/customers")]
public sealed class CustomersController(ICustomerDirectory directory, ITenantContext tenant, ICustomerDetailsService details) : OwnerControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        if (HasTenantQuery()) return BadTenantQuery();
        Response.Headers.CacheControl = "no-store";
        return Ok(await details.GetAsync(tenant.BusinessId, id, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateCustomerRequest request, CancellationToken cancellationToken)
    {
        if (HasTenantQuery()) return BadTenantQuery();
        Response.Headers.CacheControl = "no-store";
        return Ok(await details.UpdateAsync(tenant.BusinessId, id, request, cancellationToken));
    }

    private bool HasTenantQuery() => Request.Query.Keys.Any(k =>
        string.Equals(k, "tenantId", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "ownerId", StringComparison.OrdinalIgnoreCase));
    private IActionResult BadTenantQuery() => Problem(statusCode: 400, title: "Bad Request", detail: "Client-supplied tenant identifiers are prohibited.");

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null, CancellationToken cancellationToken = default)
    {
        if (Request.Query.Keys.Any(k => string.Equals(k, "tenantId", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(k, "ownerId", StringComparison.OrdinalIgnoreCase)))
            return Problem(statusCode: 400, title: "Bad Request", detail: "Client-supplied tenant identifiers are prohibited.");
        if (page < 1 || pageSize < 1 || pageSize > 100)
            return Problem(statusCode: 400, title: "Bad Request", detail: "Invalid pagination values.");
        search = search?.Trim();
        if (search?.Length > 256)
            return Problem(statusCode: 400, title: "Bad Request", detail: "Search must not exceed 256 characters.");
        return Ok(await directory.ListAsync(tenant.BusinessId, page, pageSize, cancellationToken, search));
    }
}
