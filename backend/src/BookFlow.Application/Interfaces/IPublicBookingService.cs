using BookFlow.Application.Models.PublicBooking;

namespace BookFlow.Application.Interfaces;

public interface IPublicBookingService
{
    Task<PublicBusinessProfileResponse> GetProfileAsync(string slug, CancellationToken cancellationToken);
    Task<IReadOnlyList<PublicServiceResponse>> GetServicesAsync(string slug, CancellationToken cancellationToken);
}
