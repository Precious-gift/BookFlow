using BookFlow.Api.Formatting;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Availability;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[Route("api/v1/availability")]
public sealed class AvailabilityController(IAvailabilityService service, ITenantContext tenant) : OwnerControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AvailabilityResponse>> Get(CancellationToken cancellationToken)
        => WithVersion(await service.GetAsync(tenant.BusinessId, cancellationToken));

    [HttpPut]
    public async Task<ActionResult<AvailabilityResponse>> Replace(UpdateAvailabilityRequest request, CancellationToken cancellationToken)
    {
        if (!Request.Headers.TryGetValue("If-Match", out var header))
            return Problem(statusCode: 428, title: "Precondition Required", detail: "Supply the ETag from the availability response.");

        var version = header.Count == 1 ? AvailabilityETag.Parse(header[0]) : null;
        if (version is null)
            return Problem(statusCode: 400, title: "Bad Request", detail: "If-Match requires one exact strong availability ETag.");

        try
        {
            return WithVersion(await service.ReplaceAsync(tenant.BusinessId, request, version, cancellationToken));
        }
        catch (AvailabilityChangedException ex)
        {
            return Problem(statusCode: 412, title: "Precondition Failed", detail: ex.Message);
        }
    }

    private ActionResult<AvailabilityResponse> WithVersion(VersionedAvailability result)
    {
        Response.Headers.ETag = AvailabilityETag.Format(result.RowVersion);
        return Ok(result.Schedule);
    }
}
