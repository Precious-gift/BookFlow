using BookFlow.Application.Models.Availability;

namespace BookFlow.Application.Interfaces;

public interface IAvailabilityService
{
    Task<VersionedAvailability> GetAsync(Guid businessId, CancellationToken cancellationToken);
    Task<VersionedAvailability> ReplaceAsync(Guid businessId, UpdateAvailabilityRequest request, byte[] expectedVersion, CancellationToken cancellationToken);
}
