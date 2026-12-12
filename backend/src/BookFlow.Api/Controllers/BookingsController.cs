using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Api.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookFlow.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/v1/public/b/{slug}/bookings")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class BookingsController(IBookingCreationService service) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.BookingCreation)]
    [ProducesResponseType(typeof(BookingResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BookingResponse>> Create(string slug, CreateBookingRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await service.CreateAsync(slug, request, cancellationToken));
}
