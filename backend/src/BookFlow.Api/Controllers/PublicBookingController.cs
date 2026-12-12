using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.PublicBooking;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/v1/public/b/{slug}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
public sealed class PublicBookingController(IPublicBookingService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PublicBusinessProfileResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PublicBusinessProfileResponse>> GetProfile(string slug, CancellationToken cancellationToken)
    {
        return Ok(await service.GetProfileAsync(slug, cancellationToken));
    }

    [HttpGet("services")]
    [ProducesResponseType(typeof(IReadOnlyList<PublicServiceResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PublicServiceResponse>>> GetServices(string slug, CancellationToken cancellationToken)
    {
        return Ok(await service.GetServicesAsync(slug, cancellationToken));
    }

    [HttpGet("services/{serviceId:guid}/availability")]
    [ProducesResponseType(typeof(PublicAvailabilityResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PublicAvailabilityResponse>> GetAvailability(string slug, Guid serviceId,
        [FromQuery] string? startDate, [FromQuery] string? endDate,
        [FromServices] IAvailabilityCalculationService availability, CancellationToken cancellationToken)
    {
        return Ok(await availability.GetAsync(slug, serviceId, startDate, endDate, cancellationToken));
    }
}
