using BookFlow.Application.Models.ServiceCatalog;

namespace BookFlow.Application.Interfaces;

public interface IServiceCatalogService
{
    Task<IReadOnlyList<ServiceResponse>> GetAsync(
        Guid businessId,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> CreateAsync(
        Guid businessId,
        CreateServiceRequest? request,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> UpdateAsync(
        Guid businessId,
        Guid serviceId,
        UpdateServiceRequest? request,
        CancellationToken cancellationToken = default);
}
