using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.ServiceCatalog;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class ServiceCatalogService : IServiceCatalogService
{
    private readonly BookFlowDbContext _dbContext;

    public ServiceCatalogService(BookFlowDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ServiceResponse>> GetAsync(
        Guid businessId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Services
            .AsNoTracking()
            .Where(service => service.BusinessId == businessId)
            .OrderBy(service => service.Name)
            .ThenBy(service => service.Id)
            .Select(service => new ServiceResponse
            {
                Id = service.Id,
                Name = service.Name,
                DurationMinutes = service.DurationMinutes,
                Price = service.Price,
                IsActive = service.IsActive
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<ServiceResponse> CreateAsync(
        Guid businessId,
        CreateServiceRequest? request,
        CancellationToken cancellationToken = default)
    {
        var validationErrors = ServiceCatalogValidation.Validate(request);
        if (validationErrors.Count > 0)
        {
            throw new ValidationException(validationErrors);
        }

        var service = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = businessId,
            Name = ServiceCatalogValidation.NormalizeName(request!.Name!),
            DurationMinutes = request.DurationMinutes!.Value,
            Price = request.Price!.Value,
            IsActive = request.IsActive!.Value
        };

        _dbContext.Services.Add(service);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ToResponse(service);
    }

    public async Task<ServiceResponse> UpdateAsync(
        Guid businessId,
        Guid serviceId,
        UpdateServiceRequest? request,
        CancellationToken cancellationToken = default)
    {
        var validationErrors = ServiceCatalogValidation.Validate(request);
        if (validationErrors.Count > 0)
        {
            throw new ValidationException(validationErrors);
        }

        var service = await _dbContext.Services
            .SingleOrDefaultAsync(
                candidate => candidate.Id == serviceId && candidate.BusinessId == businessId,
                cancellationToken);

        if (service == null)
        {
            throw new NotFoundException("The requested service was not found.");
        }

        service.Name = ServiceCatalogValidation.NormalizeName(request!.Name!);
        service.DurationMinutes = request.DurationMinutes!.Value;
        service.Price = request.Price!.Value;
        service.IsActive = request.IsActive!.Value;

        await _dbContext.SaveChangesAsync(cancellationToken);

        return ToResponse(service);
    }

    private static ServiceResponse ToResponse(Service service) => new()
    {
        Id = service.Id,
        Name = service.Name,
        DurationMinutes = service.DurationMinutes,
        Price = service.Price,
        IsActive = service.IsActive
    };
}
