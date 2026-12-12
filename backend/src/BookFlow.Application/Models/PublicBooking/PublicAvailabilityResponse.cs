namespace BookFlow.Application.Models.PublicBooking;

public sealed record PublicAvailabilityResponse(string TimeZoneId, IReadOnlyList<PublicAvailabilityDay> Days);

public sealed record PublicAvailabilityDay(DateOnly Date, IReadOnlyList<PublicAvailabilitySlot> Slots);

public sealed record PublicAvailabilitySlot(DateTime StartTimeUtc, DateTime EndTimeUtc);
