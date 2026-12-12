using BookFlow.Application.Models.PublicBooking;

namespace BookFlow.Application.Interfaces;

public interface IBookingCreationService
{
    Task<BookingResponse> CreateAsync(string slug, CreateBookingRequest request, CancellationToken cancellationToken);
}

public interface IBookingReferenceGenerator
{
    string Generate();
}
