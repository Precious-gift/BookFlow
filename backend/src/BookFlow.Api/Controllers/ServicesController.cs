using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.ServiceCatalog;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[Route("api/v1/services")]
public sealed class ServicesController : OwnerControllerBase
{
    private readonly IServiceCatalogService _serviceCatalogService;
    private readonly ITenantContext _tenantContext;

    public ServicesController(
        IServiceCatalogService serviceCatalogService,
        ITenantContext tenantContext)
    {
        _serviceCatalogService = serviceCatalogService;
        _tenantContext = tenantContext;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ServiceResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ServiceResponse>>> Get(CancellationToken cancellationToken)
    {
        var response = await _serviceCatalogService.GetAsync(_tenantContext.BusinessId, cancellationToken);
        return Ok(response);
    }

    [HttpPost]
    [ProducesResponseType(typeof(ServiceResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<ServiceResponse>> Create(
        [FromBody] CreateServiceRequest? request,
        CancellationToken cancellationToken)
    {
        var response = await _serviceCatalogService.CreateAsync(
            _tenantContext.BusinessId,
            request,
            cancellationToken);

        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ServiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ServiceResponse>> Update(
        Guid id,
        [FromBody] UpdateServiceRequest? request,
        CancellationToken cancellationToken)
    {
        var response = await _serviceCatalogService.UpdateAsync(
            _tenantContext.BusinessId,
            id,
            request,
            cancellationToken);

        return Ok(response);
    }
}
