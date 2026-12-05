using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.BusinessProfile;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[Route("api/v1/business-profile")]
public sealed class BusinessProfileController : OwnerControllerBase
{
    private readonly IBusinessProfileService _businessProfileService;
    private readonly ITenantContext _tenantContext;

    public BusinessProfileController(
        IBusinessProfileService businessProfileService,
        ITenantContext tenantContext)
    {
        _businessProfileService = businessProfileService;
        _tenantContext = tenantContext;
    }

    [HttpGet]
    [ProducesResponseType(typeof(BusinessProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<BusinessProfileResponse>> Get(CancellationToken cancellationToken)
    {
        var response = await _businessProfileService.GetAsync(_tenantContext.BusinessId, cancellationToken);
        return Ok(response);
    }

    [HttpPut]
    [ProducesResponseType(typeof(BusinessProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<BusinessProfileResponse>> Update(
        [FromBody] UpdateBusinessProfileRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _businessProfileService.UpdateAsync(
            _tenantContext.BusinessId,
            request,
            cancellationToken);

        return Ok(response);
    }
}
