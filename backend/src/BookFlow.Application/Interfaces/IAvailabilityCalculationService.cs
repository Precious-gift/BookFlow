using BookFlow.Application.Models.PublicBooking;

namespace BookFlow.Application.Interfaces;

public interface IAvailabilityCalculationService
{
    Task<PublicAvailabilityResponse> GetAsync(string slug, Guid serviceId, string? startDate,
        string? endDate, CancellationToken cancellationToken);
}
