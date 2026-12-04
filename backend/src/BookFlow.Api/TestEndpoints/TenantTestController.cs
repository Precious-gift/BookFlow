using BookFlow.Api.Controllers;
using BookFlow.Api.Diagnostics;
using BookFlow.Application.Interfaces;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Api.TestEndpoints;

/// <summary>
/// Development/test-only controller inheriting <see cref="OwnerControllerBase"/>.
/// Used exclusively to verify tenant isolation, claims extraction, client-supplied parameter rejection,
/// and data-scoping behavior prior to future feature controller implementations.
/// Excluded from Production via <see cref="DevelopmentOnlyAttribute"/>.
/// </summary>
[DevelopmentOnly]
[Route("api/v1/test/tenant")]
public class TenantTestController : OwnerControllerBase
{
    private readonly ITenantContext _tenantContext;
    private readonly BookFlowDbContext _dbContext;

    public TenantTestController(ITenantContext tenantContext, BookFlowDbContext dbContext)
    {
        _tenantContext = tenantContext;
        _dbContext = dbContext;
    }

    /// <summary>
    /// Returns the active tenant context resolved by TenantActionFilter.
    /// </summary>
    [HttpGet("current")]
    public IActionResult GetCurrentTenant()
    {
        return Ok(new
        {
            businessId = _tenantContext.BusinessId,
            ownerId = _tenantContext.OwnerId,
            hasResolvedTenant = _tenantContext.HasResolvedTenant
        });
    }

    /// <summary>
    /// Demonstrates tenant-scoped read of a resource (Service).
    /// Mechanically returns 404 if the resource does not exist or belongs to another business.
    /// </summary>
    [HttpGet("resource/{id:guid}")]
    public async Task<IActionResult> GetResource(Guid id, CancellationToken cancellationToken)
    {
        var service = await _dbContext.Services
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && s.BusinessId == _tenantContext.BusinessId, cancellationToken);

        if (service == null)
        {
            return NotFound();
        }

        return Ok(new
        {
            id = service.Id,
            name = service.Name,
            businessId = service.BusinessId
        });
    }

    /// <summary>
    /// Demonstrates tenant-scoped creation of a resource (Service).
    /// Used to verify service creation mutations and business activation enforcement.
    /// </summary>
    [HttpPost("resource")]
    public async Task<IActionResult> CreateResource([FromBody] TenantTestCreateDto dto, CancellationToken cancellationToken)
    {
        var service = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = _tenantContext.BusinessId,
            Name = dto.Name,
            DurationMinutes = 30,
            Price = 50.00m,
            IsActive = true
        };

        _dbContext.Services.Add(service);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = service.Id,
            name = service.Name,
            businessId = service.BusinessId
        });
    }

    /// <summary>
    /// Demonstrates tenant-scoped mutation of a resource (Service).
    /// Mechanically returns 404 if the resource does not exist or belongs to another business.
    /// </summary>
    [HttpPut("resource/{id:guid}")]
    public async Task<IActionResult> UpdateResource(Guid id, [FromBody] TenantTestUpdateDto dto, CancellationToken cancellationToken)
    {
        var service = await _dbContext.Services
            .FirstOrDefaultAsync(s => s.Id == id && s.BusinessId == _tenantContext.BusinessId, cancellationToken);

        if (service == null)
        {
            return NotFound();
        }

        service.Name = dto.Name;
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            id = service.Id,
            name = service.Name,
            businessId = service.BusinessId
        });
    }

    /// <summary>
    /// Demonstrates tenant-scoped deletion of a resource (Service).
    /// Mechanically returns 404 if the resource does not exist or belongs to another business.
    /// </summary>
    [HttpDelete("resource/{id:guid}")]
    public async Task<IActionResult> DeleteResource(Guid id, CancellationToken cancellationToken)
    {
        var service = await _dbContext.Services
            .FirstOrDefaultAsync(s => s.Id == id && s.BusinessId == _tenantContext.BusinessId, cancellationToken);

        if (service == null)
        {
            return NotFound();
        }

        _dbContext.Services.Remove(service);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Demonstrates nested resource verification across tenants.
    /// Validates that both the customer and appointment belong to the authenticated business.
    /// </summary>
    [HttpGet("nested-resource/{customerId:guid}/appointment/{appointmentId:guid}")]
    public async Task<IActionResult> GetNestedResource(Guid customerId, Guid appointmentId, CancellationToken cancellationToken)
    {
        var appointment = await _dbContext.Appointments
            .AsNoTracking()
            .FirstOrDefaultAsync(
                a => a.Id == appointmentId &&
                     a.CustomerId == customerId &&
                     a.BusinessId == _tenantContext.BusinessId,
                cancellationToken);

        if (appointment == null)
        {
            return NotFound();
        }

        return Ok(new
        {
            id = appointment.Id,
            customerId = appointment.CustomerId,
            businessId = appointment.BusinessId
        });
    }

    /// <summary>
    /// Accepts a request body to test client-supplied JSON payload attacks.
    /// Note: Request DTOs strictly omit any BusinessId property.
    /// </summary>
    [HttpPost("echo-payload")]
    public IActionResult EchoPayload([FromBody] TenantTestPayloadDto payload)
    {
        return Ok(new
        {
            name = payload.Name,
            nestedDetail = payload.Nested?.Detail,
            resolvedBusinessId = _tenantContext.BusinessId
        });
    }

    /// <summary>
    /// Demonstrates DELETE request with a body to verify tenant isolation inspection on DELETE requests.
    /// </summary>
    [HttpDelete("delete-with-body")]
    public IActionResult DeleteWithBody([FromBody] TenantTestPayloadDto payload)
    {
        return Ok(new
        {
            name = payload.Name,
            resolvedBusinessId = _tenantContext.BusinessId
        });
    }

    /// <summary>
    /// Demonstrates form submission (x-www-form-urlencoded or multipart/form-data)
    /// to verify non-JSON tenant identifier detection.
    /// </summary>
    [HttpPost("form-endpoint")]
    public IActionResult FormEndpoint([FromForm] TenantTestFormDto form)
    {
        return Ok(new
        {
            name = form.Name,
            resolvedBusinessId = _tenantContext.BusinessId
        });
    }

    /// <summary>
    /// Accepts a collection request body to verify reflection checks on collections.
    /// </summary>
    [HttpPost("collection-payload")]
    public IActionResult CollectionPayload([FromBody] List<TenantTestPayloadDto> items)
    {
        return Ok(new
        {
            count = items.Count,
            resolvedBusinessId = _tenantContext.BusinessId
        });
    }
}

public class TenantTestFormDto
{
    public string Name { get; set; } = string.Empty;
}

public class TenantTestPayloadDto
{
    public string Name { get; set; } = string.Empty;
    public TenantTestNestedPayloadDto? Nested { get; set; }
}

public class TenantTestNestedPayloadDto
{
    public string Detail { get; set; } = string.Empty;
}

public class TenantTestUpdateDto
{
    public string Name { get; set; } = string.Empty;
}

public class TenantTestCreateDto
{
    public string Name { get; set; } = string.Empty;
}

