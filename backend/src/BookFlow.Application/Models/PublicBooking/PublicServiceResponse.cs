namespace BookFlow.Application.Models.PublicBooking;

public sealed record PublicServiceResponse(Guid Id, string Name, int DurationMinutes, decimal Price);
